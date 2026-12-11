using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tracking;

/// <summary>A stretch of speech that was not in the script (an ad-lib), or a stretch where the place was lost.</summary>
/// <param name="LineIndex">The display line the speaker was on when it started.</param>
/// <param name="Start">Run time (seconds of listening) when it started.</param>
/// <param name="Duration">Seconds it lasted.</param>
/// <param name="Lost">True when the tracker had lost the place, false for a plain ad-lib.</param>
public sealed record OffScriptStretch(int LineIndex, double Start, double Duration, bool Lost);

/// <summary>A run of consecutive spoken lines read noticeably slower or faster than the speaker's typical pace.</summary>
/// <param name="FirstLine">First display line of the run.</param>
/// <param name="LastLine">Last display line of the run.</param>
/// <param name="WordsPerMinute">Pace over the run.</param>
/// <param name="Slower">True when slower than typical, false when faster.</param>
public sealed record PaceSection(int FirstLine, int LastLine, double WordsPerMinute, bool Slower);

/// <summary>What happened in one run through the script.</summary>
public sealed record RehearsalReport(
    double TotalSeconds,
    double ReadingSeconds,
    int WordsRead,
    int WordsInScript,
    double WordsPerMinute,
    IReadOnlyList<int> SkippedLines,
    IReadOnlyList<OffScriptStretch> OffScript,
    IReadOnlyList<PaceSection> PaceSections,
    bool ReachedEnd)
{
    public bool IsEmpty => WordsRead == 0;
}

/// <summary>
/// Watches one run (position updates and start/pause) and builds a <see cref="RehearsalReport"/>:
/// total time, pace, lines not read, ad-libs and sections read slower or faster than usual.
/// Time is passed in by the caller (seconds from any fixed origin), so it is testable and only
/// counts while listening. It observes the tracker; it never moves the position.
/// </summary>
public sealed class RehearsalRecorder
{
    /// <summary>A forward move longer than this many words is a skip, not words the recogniser missed.</summary>
    public int MaxReadStep { get; init; } = 4;

    /// <summary>Off-script stretches shorter than this are not reported (a cough, a stray word).</summary>
    public double MinOffScriptSeconds { get; init; } = 1.5;

    /// <summary>Lines with fewer words than this are not judged for pace; a short line's timing is noise.</summary>
    public int MinWordsForPace { get; init; } = 4;

    /// <summary>A line is "slow" below this fraction of the speaker's typical line pace.</summary>
    public double SlowFactor { get; init; } = 0.7;

    /// <summary>A line is "fast" above this multiple of the speaker's typical line pace.</summary>
    public double FastFactor { get; init; } = 1.35;

    private readonly ScriptDocument _script;
    private readonly bool[] _read;
    private readonly double[] _reachedAt; // reading clock when each token was first read, NaN if never
    private readonly List<OffScriptStretch> _offScript = [];
    private int _position = -1;
    private TrackingState _state = TrackingState.Waiting;
    private bool _listening;
    private double _lastTime;
    private double _listenSeconds;
    private double _readingSeconds;
    private double _offStart = double.NaN; // listening clock when the current off-script stretch began
    private bool _offLost;
    private int _offLine;

    public RehearsalRecorder(ScriptDocument script)
    {
        _script = script;
        _read = new bool[script.Tokens.Count];
        _reachedAt = new double[script.Tokens.Count];
        Array.Fill(_reachedAt, double.NaN);
    }

    /// <summary>Seconds spent listening so far (pauses excluded).</summary>
    public double ListenSeconds => _listenSeconds;

    /// <summary>Seconds spent listening while following the script (ad-libs and lost stretches excluded).</summary>
    public double ReadingSeconds => _readingSeconds;

    /// <summary>Brings the clocks up to <paramref name="time"/> without any other change (for a ticking display).</summary>
    public void Tick(double time) => Advance(time);

    /// <summary>The speaker pressed start (or resumed).</summary>
    public void Start(double time)
    {
        if (_listening) return;
        _listening = true;
        _lastTime = time;
    }

    /// <summary>The speaker pressed pause. Paused time is not counted.</summary>
    public void Pause(double time)
    {
        if (!_listening) return;
        Advance(time);
        CloseOffScript();
        _listening = false;
    }

    /// <summary>A position update from the tracker.</summary>
    public void OnPosition(int position, TrackingState state, double time)
    {
        Advance(time);
        if (position > _position)
        {
            if (position - _position <= MaxReadStep)
            {
                for (int i = Math.Max(_position + 1, 0); i <= position && i < _read.Length; i++) MarkRead(i);
            }
            else if (position < _read.Length)
            {
                MarkRead(position); // a jump ahead: only the word that matched counts as read
            }
        }
        else if (position >= 0 && position < _read.Length)
        {
            MarkRead(position); // a jump back: re-reading a line
        }
        _position = position;
        SetState(state);
    }

    /// <summary>A manual move (click, arrow keys). Words passed over are not counted as read.</summary>
    public void OnSeek(int position, double time)
    {
        Advance(time);
        _position = position;
    }

    private void MarkRead(int token)
    {
        _read[token] = true;
        if (double.IsNaN(_reachedAt[token])) _reachedAt[token] = _readingSeconds;
    }

    private void SetState(TrackingState state)
    {
        bool wasOff = _state is TrackingState.OffScript or TrackingState.Searching;
        bool isOff = state is TrackingState.OffScript or TrackingState.Searching;
        _state = state;
        if (!_listening) return;
        if (isOff && !wasOff)
        {
            _offStart = _listenSeconds;
            _offLost = state == TrackingState.Searching;
            _offLine = _script.LineOf(Math.Max(_position, 0));
        }
        else if (isOff)
        {
            _offLost |= state == TrackingState.Searching;
        }
        else if (wasOff)
        {
            CloseOffScript();
        }
    }

    private void CloseOffScript()
    {
        if (double.IsNaN(_offStart)) return;
        double duration = _listenSeconds - _offStart;
        if (duration >= MinOffScriptSeconds) _offScript.Add(new OffScriptStretch(_offLine, _offStart, duration, _offLost));
        _offStart = double.NaN;
    }

    private void Advance(double time)
    {
        if (!_listening)
        {
            _lastTime = time;
            return;
        }
        double dt = Math.Max(0, time - _lastTime);
        _lastTime = time;
        _listenSeconds += dt;
        if (_state is not (TrackingState.OffScript or TrackingState.Searching) && _position >= 0) _readingSeconds += dt;
    }

    /// <summary>The report so far; can be called mid-run. <paramref name="time"/> brings the clocks up to date.</summary>
    public RehearsalReport Build(double time)
    {
        Advance(time);
        var offScript = new List<OffScriptStretch>(_offScript);
        if (!double.IsNaN(_offStart) && _listenSeconds - _offStart >= MinOffScriptSeconds)
        {
            offScript.Add(new OffScriptStretch(_offLine, _offStart, _listenSeconds - _offStart, _offLost));
        }

        int wordsRead = _read.Count(r => r);
        double wpm = _readingSeconds > 1 ? wordsRead / _readingSeconds * 60 : 0;

        // A spoken line counts as skipped when fewer than half its words were read, and the run went past it.
        int lastReadLine = -1;
        for (int i = _read.Length - 1; i >= 0; i--)
        {
            if (_read[i]) { lastReadLine = _script.Tokens[i].LineIndex; break; }
        }
        var skipped = new List<int>();
        foreach (var group in _script.Tokens.GroupBy(t => t.LineIndex))
        {
            if (group.Key >= lastReadLine) break;
            int read = group.Count(t => _read[t.Index]);
            if (read * 2 < group.Count()) skipped.Add(group.Key);
        }

        bool reachedEnd = _read.Length > 0 && _read[^1];
        return new RehearsalReport(_listenSeconds, _readingSeconds, wordsRead, _read.Length, wpm,
            skipped, offScript, PaceSections(), reachedEnd);
    }

    /// <summary>
    /// Per-line pace from the line's first word to its last, so the natural breath between lines
    /// is not counted against either line.
    /// </summary>
    private List<PaceSection> PaceSections()
    {
        var sections = new List<PaceSection>();
        var measured = new List<(int Line, int Words, double Seconds)>();
        foreach (var g in _script.Tokens.GroupBy(t => t.LineIndex))
        {
            var times = g.Select(t => _reachedAt[t.Index]).Where(x => !double.IsNaN(x)).ToList();
            if (g.Count() < MinWordsForPace || times.Count < MinWordsForPace) continue;
            double seconds = times.Max() - times.Min();
            if (seconds <= 0) continue;
            measured.Add((g.Key, times.Count - 1, seconds)); // n words span n-1 gaps
        }
        if (measured.Count < 3) return sections;

        // Compare against the speaker's typical line (the median), so one slow stretch does not
        // drag the reference down and make the rest look fast.
        var paces = measured.Select(m => m.Words / m.Seconds * 60).Order().ToList();
        double typical = paces[paces.Count / 2];
        var judged = measured.Select(m =>
        {
            double pace = m.Words / m.Seconds * 60;
            int kind = pace < typical * SlowFactor ? -1 : pace > typical * FastFactor ? 1 : 0; // -1 slow, 1 fast
            return (m.Line, m.Words, m.Seconds, Kind: kind);
        }).ToList();

        // Merge neighbouring lines of the same kind into one section.
        int k = 0;
        while (k < judged.Count)
        {
            if (judged[k].Kind == 0) { k++; continue; }
            int end = k;
            while (end + 1 < judged.Count && judged[end + 1].Kind == judged[k].Kind) end++;
            int words = 0;
            double seconds = 0;
            for (int j = k; j <= end; j++) { words += judged[j].Words; seconds += judged[j].Seconds; }
            sections.Add(new PaceSection(judged[k].Line, judged[end].Line, words / seconds * 60, judged[k].Kind < 0));
            k = end + 1;
        }
        return sections;
    }
}
