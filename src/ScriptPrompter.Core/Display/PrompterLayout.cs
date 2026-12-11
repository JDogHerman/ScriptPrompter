namespace ScriptPrompter.Core.Display;

/// <summary>
/// Layout rules for the prompter area that do not need WPF: side margins, mirroring for
/// beam-splitter glass, and choosing a font that is actually installed.
/// </summary>
public static class PrompterLayout
{
    /// <summary>Widest side margin, as a fraction of the width, so a column of text always remains.</summary>
    public const double MaxMarginFraction = 0.3;

    /// <summary>Text never touches the edge of the window, whatever the setting.</summary>
    public const double MinSideMargin = 16;

    public const string DefaultFontFamily = "Segoe UI";

    public static double ClampMarginFraction(double fraction) =>
        double.IsFinite(fraction) ? Math.Clamp(fraction, 0, MaxMarginFraction) : 0;

    /// <summary>Left and right margin in pixels for a prompter area of the given width.</summary>
    public static double SideMargin(double width, double fraction) =>
        Math.Max(MinSideMargin, Math.Max(0, width) * ClampMarginFraction(fraction));

    /// <summary>
    /// Scale factors for the prompter area. Mirroring left-right undoes the reflection in
    /// teleprompter glass; flipping upside down is for rigs where the monitor lies face up.
    /// </summary>
    public static (double X, double Y) MirrorScale(bool horizontal, bool vertical) =>
        (horizontal ? -1 : 1, vertical ? -1 : 1);

    /// <summary>
    /// The installed family matching the saved name (ignoring case), or the default when the
    /// saved font is not on this computer, e.g. settings copied from another machine.
    /// </summary>
    public static string ResolveFontFamily(string? requested, IEnumerable<string> installed)
    {
        var list = installed as IReadOnlyCollection<string> ?? installed.ToList();
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var match = list.FirstOrDefault(f => string.Equals(f, requested.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return list.FirstOrDefault(f => string.Equals(f, DefaultFontFamily, StringComparison.OrdinalIgnoreCase))
            ?? DefaultFontFamily;
    }
}
