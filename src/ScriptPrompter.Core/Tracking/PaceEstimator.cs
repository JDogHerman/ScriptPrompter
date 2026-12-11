using System.Globalization;

namespace ScriptPrompter.Core.Tracking;

/// <summary>How the run is doing against the target length.</summary>
public enum TimeCueLevel
{
    /// <summary>No target set, or not enough reading yet to say.</summary>
    None,
    OnTime,
    /// <summary>The projected finish is past the target.</summary>
    RunningLong,
    /// <summary>The projected finish is well before the target.</summary>
    RunningShort,
}

/// <summary>What the status bar shows about pace and time.</summary>
/// <param name="WordsPerMinute">The speaker's recent pace, or the default before it is measured.</param>
/// <param name="Measured">False while still using the default pace.</param>
/// <param name="SecondsLeft">Estimated time to read the rest of the script at that pace.</param>
/// <param name="ProjectedTotal">Time so far plus time left.</param>
/// <param name="Level">Against the target, if there is one.</param>
/// <param name="OffBySeconds">How far the projection is over (positive) or under (negative) the target.</param>
public readonly record struct TimeCue(double WordsPerMinute, bool Measured, double SecondsLeft, double ProjectedTotal, TimeCueLevel Level, double OffBySeconds);

/// <summary>
/// Estimates the speaker's pace from matched words over a recent window of reading time, and from it
/// the time left and whether the run will finish over a target length. Reads positions only; it never
/// moves the view (scrolling stays driven by matched words).
/// </summary>
public sealed class PaceEstimator
{
    private readonly int _totalWords;
    private readonly Queue<(double Time, int Words)> _samples = new();
    private int _wordsRead;
    private int _lastPosition = -1;

    public PaceEstimator(int totalWords) => _totalWords = totalWords;

    /// <summary>Pace assumed before the speaker has read enough to measure (a typical presenting pace).</summary>
    public double DefaultWordsPerMinute { get; init; } = 150;

    /// <summary>Recent reading time the pace is measured over.</summary>
    public double WindowSeconds { get; init; } = 45;

    /// <summary>Reading time needed before the measured pace replaces the default.</summary>
    public double MinMeasureSeconds { get; init; } = 8;

    /// <summary>Over or under the target by less than this fraction (and 10 seconds) still counts as on time.</summary>
    public double Tolerance { get; init; } = 0.05;

    /// <summary>
    /// A position update. <paramref name="readingSeconds"/> is a clock that only runs while the speaker
    /// is reading the script (paused and off-script time left out), such as <see cref="RehearsalRecorder.ReadingSeconds"/>.
    /// </summary>
    public void Add(double readingSeconds, int position)
    {
        int step = position - _lastPosition;
        if (step > 0 && step <= 4) _wordsRead += step; // larger jumps are skips, not reading
        _lastPosition = position;
        _samples.Enqueue((readingSeconds, _wordsRead));
        while (_samples.Count > 2 && readingSeconds - _samples.Peek().Time > WindowSeconds) _samples.Dequeue();
    }

    /// <summary>A manual move: the place changes but no words were read.</summary>
    public void Seek(int position) => _lastPosition = position;

    /// <summary>Recent pace, or null while there is not enough reading to measure it.</summary>
    public double? MeasuredWordsPerMinute
    {
        get
        {
            if (_samples.Count < 2) return null;
            var first = _samples.Peek();
            var last = _samples.Last();
            double seconds = last.Time - first.Time;
            int words = last.Words - first.Words;
            if (seconds < MinMeasureSeconds || words <= 0) return null;
            return words / seconds * 60;
        }
    }

    /// <summary>Pace, time left and the target check, for a speaker at <paramref name="position"/>.</summary>
    /// <param name="elapsedSeconds">Time spent so far in the run (pauses left out).</param>
    /// <param name="targetSeconds">Target length of the whole run, or null for none.</param>
    public TimeCue Cue(int position, double elapsedSeconds, double? targetSeconds)
    {
        double? measured = MeasuredWordsPerMinute;
        double wpm = measured ?? DefaultWordsPerMinute;
        int left = Math.Max(0, _totalWords - 1 - position);
        double secondsLeft = left / wpm * 60;
        double projected = elapsedSeconds + secondsLeft;

        var level = TimeCueLevel.None;
        double off = 0;
        if (targetSeconds is > 0 and double target)
        {
            off = projected - target;
            double slack = Math.Max(10, target * Tolerance);
            // Before the pace is measured, only the plain estimate is shown: a nudge needs evidence.
            level = measured is null ? TimeCueLevel.None
                : off > slack ? TimeCueLevel.RunningLong
                : off < -slack ? TimeCueLevel.RunningShort
                : TimeCueLevel.OnTime;
        }
        return new TimeCue(wpm, measured is not null, secondsLeft, projected, level, off);
    }

    /// <summary>One line for the status bar, e.g. "152 wpm · 3:40 left · 0:45 over target".</summary>
    public static string Describe(TimeCue cue)
    {
        string pace = cue.Measured ? $"{cue.WordsPerMinute:0} wpm" : $"about {cue.WordsPerMinute:0} wpm";
        string text = $"{pace}  ·  {RehearsalReportText.Duration(cue.SecondsLeft)} left";
        return cue.Level switch
        {
            TimeCueLevel.RunningLong => $"{text}  ·  {RehearsalReportText.Duration(cue.OffBySeconds)} over target",
            TimeCueLevel.RunningShort => $"{text}  ·  {RehearsalReportText.Duration(-cue.OffBySeconds)} under target",
            TimeCueLevel.OnTime => $"{text}  ·  on time",
            _ => text,
        };
    }

    /// <summary>
    /// Reads a target length typed by the speaker: "5" (minutes), "4:30", "1:02:00", "90s". Blank or
    /// zero means no target. Returns false for anything else.
    /// </summary>
    public static bool TryParseDuration(string? text, out double? seconds)
    {
        seconds = null;
        text = text?.Trim().ToLowerInvariant() ?? "";
        if (text.Length == 0) return true;
        double value;
        if (text.EndsWith('s') && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) { }
        else if (text.EndsWith("min", StringComparison.Ordinal) && double.TryParse(text[..^3], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) value *= 60;
        else if (text.EndsWith('m') && double.TryParse(text[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) value *= 60;
        else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) value *= 60;
        else
        {
            var parts = text.Split(':');
            if (parts.Length is < 2 or > 3) return false;
            value = 0;
            foreach (var part in parts)
            {
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
                value = value * 60 + n;
            }
        }
        if (value < 0 || !double.IsFinite(value)) return false;
        seconds = value == 0 ? null : value;
        return true;
    }
}
