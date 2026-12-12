namespace ScriptPrompter.Core.Tracking;

/// <summary>When the auto-scroll fallback may take over. Off unless the speaker turns it on.</summary>
public enum FallbackMode
{
    /// <summary>Never: scrolling follows matched words only (the default).</summary>
    Off,
    /// <summary>Only when the microphone stops delivering sound: unplugged, failed, or sending pure digital silence.</summary>
    MicDropout,
    /// <summary>Also when the microphone works but no speech has been heard for a while.</summary>
    NoSpeech,
}

/// <summary>Why the fallback is scrolling.</summary>
public enum FallbackReason
{
    None,
    MicDropout,
    NoSpeech,
}

/// <summary>
/// Opt-in safety net for live use: if the microphone drops out (or, in <see cref="FallbackMode.NoSpeech"/>,
/// nothing is heard for a while), the place keeps moving at the speaker's last measured pace until the
/// microphone and recogniser hear them again, and then matched words take over. With the mode
/// <see cref="FallbackMode.Off"/> it never moves anything, so pauses and ad-libs hold the place as usual.
/// It only starts once the speaker has read some of the script since starting or jumping, so pausing
/// before the first word, or after clicking a line, never scrolls.
/// All times are seconds on one clock; the window calls <see cref="Tick"/> a few times a second.
/// </summary>
public sealed class AutoScrollFallback
{
    private double _lastSound = double.NegativeInfinity;
    private double _lastBuffer = double.NegativeInfinity;
    private double _lastSpeech = double.NegativeInfinity;
    private double _lastTick = double.NaN;
    private double _carry;
    private bool _micFailed;
    private bool _readSinceStart;

    public FallbackMode Mode { get; set; } = FallbackMode.Off;

    /// <summary>Seconds without any sound (or any audio at all) before a dropout counts.</summary>
    public double DropoutSeconds { get; init; } = 2.0;

    /// <summary>Seconds without hearing speech before <see cref="FallbackMode.NoSpeech"/> takes over.</summary>
    public double NoSpeechSeconds { get; set; } = 4.0;

    /// <summary>
    /// Peak level below which a buffer counts as no sound at all. A working microphone in a quiet
    /// room still picks up some hiss well above this; a dead or muted one sends zeros.
    /// </summary>
    public float SilencePeak { get; init; } = 0.0004f;

    /// <summary>Pace limits, so a bad measurement can never race or crawl.</summary>
    public double MinWordsPerMinute { get; init; } = 80;

    public double MaxWordsPerMinute { get; init; } = 220;

    public bool IsActive => Reason != FallbackReason.None;

    public FallbackReason Reason { get; private set; }

    /// <summary>Listening started (Space): timers restart and the fallback waits for the first matched words.</summary>
    public void Start(double time)
    {
        _lastSound = _lastBuffer = _lastSpeech = _lastTick = time;
        _micFailed = false;
        _readSinceStart = false;
        Stop();
    }

    /// <summary>A manual move or a pause: the fallback stops and waits for reading to resume.</summary>
    public void Seek(double time)
    {
        _lastSpeech = time;
        _readSinceStart = false;
        Stop();
    }

    /// <summary>One buffer from the microphone with its peak level.</summary>
    public void Audio(double time, float peak)
    {
        _lastBuffer = time;
        _micFailed = false;
        if (peak >= SilencePeak) _lastSound = time;
    }

    /// <summary>The microphone reported an error or was unplugged.</summary>
    public void MicFailed() => _micFailed = true;

    /// <summary>The recogniser heard words (on script or not): the speaker is audible again.</summary>
    public void Heard(double time)
    {
        _lastSpeech = time;
        if (Reason == FallbackReason.NoSpeech) Stop();
    }

    /// <summary>Matched script words moved the place.</summary>
    public void Matched(double time)
    {
        _lastSpeech = time;
        _readSinceStart = true;
        Stop();
    }

    /// <summary>
    /// Call regularly while listening. Returns the new position when the fallback moves the place,
    /// or null when it leaves it where it is.
    /// </summary>
    /// <param name="position">Current position (last token said).</param>
    /// <param name="lastToken">Last token index of the script; the fallback stops there.</param>
    /// <param name="wordsPerMinute">The speaker's measured pace, or a default.</param>
    public int? Tick(double time, int position, int lastToken, double wordsPerMinute)
    {
        double dt = double.IsNaN(_lastTick) ? 0 : Math.Clamp(time - _lastTick, 0, 0.5);
        _lastTick = time;

        var reason = Evaluate(time);
        if (reason == FallbackReason.None)
        {
            Stop();
            return null;
        }
        if (Reason != reason) _carry = 0; // just took over: start from a whole word
        Reason = reason;

        if (position >= lastToken) return null;
        double wpm = Math.Clamp(wordsPerMinute, MinWordsPerMinute, MaxWordsPerMinute);
        _carry += wpm / 60 * dt;
        int words = (int)_carry;
        if (words <= 0) return null;
        _carry -= words;
        return Math.Min(lastToken, position + words);
    }

    /// <summary>No audio, an error, or nothing but digital silence for a while. Ends as soon as sound is back.</summary>
    private bool MicDown(double time) =>
        _micFailed || time - _lastBuffer > DropoutSeconds || time - _lastSound > DropoutSeconds;

    private FallbackReason Evaluate(double time)
    {
        if (Mode == FallbackMode.Off || !_readSinceStart) return FallbackReason.None;
        if (MicDown(time)) return FallbackReason.MicDropout;
        if (Mode == FallbackMode.NoSpeech && time - _lastSpeech > NoSpeechSeconds) return FallbackReason.NoSpeech;
        return FallbackReason.None;
    }

    private void Stop()
    {
        Reason = FallbackReason.None;
        _carry = 0;
    }
}
