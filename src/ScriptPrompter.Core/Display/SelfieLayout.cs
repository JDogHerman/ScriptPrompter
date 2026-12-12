namespace ScriptPrompter.Core.Display;

/// <summary>Where the webcam sits on the screen, so the text can be placed just under it.</summary>
public enum CameraPosition
{
    TopCenter,
    TopLeft,
    TopRight,
}

/// <summary>
/// Selfie mode layout: the line being read sits near the top of the screen in a narrow column under
/// the webcam, so the speaker's eyes stay close to the lens while recording.
/// </summary>
public static class SelfieLayout
{
    public const double DefaultColumnFraction = 0.45;
    public const double MinColumnFraction = 0.2;
    public const double MaxColumnFraction = 1.0;

    /// <summary>Reading line height as a fraction of the prompter area, measured from the top.</summary>
    public const double DefaultReadingZone = 0.08;
    public const double MaxReadingZone = 0.4;

    public static double ClampColumnFraction(double fraction) =>
        double.IsFinite(fraction) ? Math.Clamp(fraction, MinColumnFraction, MaxColumnFraction) : DefaultColumnFraction;

    public static double ClampReadingZone(double fraction) =>
        double.IsFinite(fraction) ? Math.Clamp(fraction, 0, MaxReadingZone) : DefaultReadingZone;

    /// <summary>
    /// Left and right margins in pixels that leave a column of the given share of the width under
    /// the camera. A camera in a corner puts the column against that side.
    /// </summary>
    public static (double Left, double Right) Margins(double width, double columnFraction, CameraPosition camera)
    {
        width = Math.Max(0, width);
        double edge = PrompterLayout.MinSideMargin;
        double column = Math.Max(0, Math.Min(width * ClampColumnFraction(columnFraction), width - 2 * edge));
        double spare = Math.Max(0, width - column);
        return camera switch
        {
            CameraPosition.TopLeft => (edge, Math.Max(edge, spare - edge)),
            CameraPosition.TopRight => (Math.Max(edge, spare - edge), edge),
            _ => (Math.Max(edge, spare / 2), Math.Max(edge, spare / 2)),
        };
    }
}
