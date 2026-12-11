namespace ScriptPrompter.Core.Display;

/// <summary>A connected display, in device pixels.</summary>
/// <param name="Id">Stable name from the system (for example \\.\DISPLAY2), saved in settings.</param>
/// <param name="Left">Left edge.</param>
/// <param name="Top">Top edge.</param>
/// <param name="Width">Width.</param>
/// <param name="Height">Height.</param>
/// <param name="IsPrimary">The display with the taskbar and, usually, the laptop's own screen.</param>
public sealed record DisplayInfo(string Id, int Left, int Top, int Width, int Height, bool IsPrimary)
{
    /// <summary>"Display 2 (1920 × 1080)" style name for a picker.</summary>
    public string Describe(int number) => $"Display {number}{(IsPrimary ? " (main)" : "")}  {Width} × {Height}";
}

/// <summary>Which display the second-screen output goes to.</summary>
public static class OutputDisplay
{
    /// <summary>
    /// The saved display if it is still connected; otherwise the first display that is not the main
    /// one; otherwise null (only one display: the output would cover the controls).
    /// </summary>
    public static DisplayInfo? Choose(IReadOnlyList<DisplayInfo> displays, string? savedId)
    {
        if (savedId is not null)
        {
            var saved = displays.FirstOrDefault(d => string.Equals(d.Id, savedId, StringComparison.OrdinalIgnoreCase));
            if (saved is not null) return saved;
        }
        return displays.FirstOrDefault(d => !d.IsPrimary);
    }
}
