using System.Globalization;

namespace ScriptPrompter.Core.Recording;

/// <summary>One way a camera can deliver video: frame size and frames per second.</summary>
public readonly record struct VideoFormat(int Width, int Height, double FrameRate)
{
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Width}×{Height}, {FrameRate:0.##} fps");
}

/// <summary>
/// Choices for selfie-mode recording that do not need the camera: which of the camera's formats to
/// use, what to call the file, and which recording microphone matches the one used for tracking.
/// Recordings are local files only.
/// </summary>
public static class RecordingPlan
{
    public const int DefaultHeight = 1080;
    public const double DefaultFrameRate = 30;

    /// <summary>
    /// The format closest to what was asked for: the wanted height if the camera has it, else the
    /// tallest below it, else the smallest above it; then the nearest frame rate (higher on a tie),
    /// then the widest frame.
    /// </summary>
    public static VideoFormat? Choose(IEnumerable<VideoFormat> available, int wantedHeight, double wantedFrameRate)
    {
        var usable = available.Where(f => f.Width > 0 && f.Height > 0 && f.FrameRate > 0).ToList();
        if (usable.Count == 0) return null;
        int height = usable.Any(f => f.Height == wantedHeight) ? wantedHeight
            : usable.Where(f => f.Height < wantedHeight).Select(f => f.Height).DefaultIfEmpty(0).Max() is var below and > 0 ? below
            : usable.Min(f => f.Height);
        return usable.Where(f => f.Height == height)
            .OrderBy(f => Math.Round(Math.Abs(f.FrameRate - wantedFrameRate), 2))
            .ThenByDescending(f => f.FrameRate)
            .ThenByDescending(f => f.Width)
            .First();
    }

    /// <summary>Frame heights the camera offers, tallest first, for the resolution list.</summary>
    public static IReadOnlyList<int> Heights(IEnumerable<VideoFormat> available) =>
        [.. available.Where(f => f.Height > 0).Select(f => f.Height).Distinct().OrderDescending()];

    /// <summary>Frame rates offered at a height, rounded to whole frames (29.97 shows as 30), highest first.</summary>
    public static IReadOnlyList<int> FrameRates(IEnumerable<VideoFormat> available, int height) =>
        [.. available.Where(f => f.Height == height && f.FrameRate > 0).Select(f => (int)Math.Round(f.FrameRate)).Distinct().OrderDescending()];

    /// <summary>"Keynote 2026-12-12 09-30-05.mp4": the script's name and when the take started, safe for any folder.</summary>
    public static string FileName(string? scriptName, DateTime started)
    {
        // Not Path.GetFileNameWithoutExtension: on Windows it reads "Q:" in "Q:A.txt" as a drive.
        string name = scriptName ?? "";
        name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
        int dot = name.LastIndexOf('.');
        if (dot > 0) name = name[..dot];
        name = name.Trim();
        var invalid = Path.GetInvalidFileNameChars().Concat(['\\', '/', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        name = new string([.. name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c)]).Trim(' ', '.');
        if (name.Length > 60) name = name[..60].TrimEnd(' ', '.');
        if (name.Length == 0) name = "Recording";
        return $"{name} {started.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture)}.mp4";
    }

    /// <summary>
    /// Index of the recording microphone that is the tracking microphone. The tracking list gives
    /// names cut to 31 characters, so a name that starts with it matches. Null means the Windows default.
    /// </summary>
    public static int? MatchMicrophone(IReadOnlyList<string> recordingNames, string? trackingName)
    {
        if (string.IsNullOrWhiteSpace(trackingName)) return null;
        string wanted = trackingName.Trim();
        for (int i = 0; i < recordingNames.Count; i++)
            if (string.Equals(recordingNames[i].Trim(), wanted, StringComparison.OrdinalIgnoreCase)) return i;
        for (int i = 0; i < recordingNames.Count; i++)
            if (recordingNames[i].Trim().StartsWith(wanted, StringComparison.OrdinalIgnoreCase)) return i;
        return null;
    }

    /// <summary>Length of a take for the recording light: 0:42, 12:05, 1:02:03.</summary>
    public static string Elapsed(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{time.Minutes}:{time.Seconds:00}");
    }
}
