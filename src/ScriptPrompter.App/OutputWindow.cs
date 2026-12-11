using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ScriptPrompter.Core.Display;

namespace ScriptPrompter.App;

/// <summary>
/// Second-screen output: a borderless full-screen window on another display that shows only the
/// prompter (script and reading-zone arrow), drawn live from the main window, so it always matches
/// it exactly. It has its own mirroring for the glass; the main window keeps the controls.
/// </summary>
public sealed class OutputWindow : Window
{
    private readonly Rectangle _view;

    public OutputWindow(Visual source, DisplayInfo display, Matrix fromDevice)
    {
        Title = "ScriptPrompter output";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Cursor = Cursors.None;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _view = new Rectangle
        {
            Fill = new VisualBrush(source) { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Top },
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        Content = new Grid { Children = { _view } };
        MoveTo(display, fromDevice);
    }

    /// <summary>
    /// Puts the window on a display and fills it. <paramref name="fromDevice"/> converts device pixels
    /// to the main window's units; the small window is placed in the middle of the display so it lands
    /// there whatever each monitor's scaling, then maximising fills that display at its own DPI.
    /// </summary>
    public void MoveTo(DisplayInfo display, Matrix fromDevice)
    {
        WindowState = WindowState.Normal;
        var centre = fromDevice.Transform(new Point(display.Left + display.Width / 2.0, display.Top + display.Height / 2.0));
        Width = 320;
        Height = 240;
        Left = centre.X - Width / 2;
        Top = centre.Y - Height / 2;
        if (IsLoaded) WindowState = WindowState.Maximized;
        else Loaded += (_, _) => WindowState = WindowState.Maximized;
    }

    public void SetBackground(Color color) => Background = new SolidColorBrush(color);

    public void SetMirror(bool horizontal, bool vertical)
    {
        var (x, y) = PrompterLayout.MirrorScale(horizontal, vertical);
        _view.RenderTransform = x == 1 && y == 1 ? Transform.Identity : new ScaleTransform(x, y);
    }
}
