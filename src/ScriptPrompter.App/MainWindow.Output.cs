using System.Windows;
using System.Windows.Media;
using ScriptPrompter.Core.Display;

namespace ScriptPrompter.App;

/// <summary>Second-screen output: opens, moves and mirrors the <see cref="OutputWindow"/>.</summary>
public partial class MainWindow
{
    private OutputWindow? _output;
    private IReadOnlyList<DisplayInfo> _displays = [];
    private bool _loadingOutputOptions;

    private void LoadOutputOptions()
    {
        _loadingOutputOptions = true;
        OutputMirrorHBox.IsChecked = _settings.OutputMirrorHorizontal;
        OutputMirrorVBox.IsChecked = _settings.OutputMirrorVertical;
        RefreshDisplays();
        _loadingOutputOptions = false;
    }

    /// <summary>Re-lists the displays (one may have been plugged in since).</summary>
    private void RefreshDisplays()
    {
        bool was = _loadingOutputOptions;
        _loadingOutputOptions = true;
        _displays = DisplayMonitors.List();
        OutputScreenBox.ItemsSource = _displays.Select((d, i) => d.Describe(i + 1)).ToList();
        var chosen = OutputDisplay.Choose(_displays, _settings.OutputDisplayId);
        OutputScreenBox.SelectedIndex = chosen is null ? -1 : _displays.ToList().IndexOf(chosen);
        _loadingOutputOptions = was;
    }

    private void OnOutputScreensOpening(object? sender, EventArgs e) => RefreshDisplays();

    private void OnOutputToggle(object sender, RoutedEventArgs e) => ToggleOutput();

    private void ToggleOutput()
    {
        if (_output is not null)
        {
            _output.Close();
            return;
        }

        RefreshDisplays();
        var display = OutputDisplay.Choose(_displays, _settings.OutputDisplayId);
        if (display is null || display.IsPrimary && _displays.Count == 1)
        {
            OutputButton.IsChecked = false;
            UpdateStatus("Second screen: connect another display (or extend the desktop in Windows display settings) first");
            return;
        }

        _output = new OutputWindow(PrompterContent, display, FromDevice());
        _output.SetBackground(Palette().Background);
        _output.SetMirror(_settings.OutputMirrorHorizontal, _settings.OutputMirrorVertical);
        _output.Closed += (_, _) =>
        {
            _output = null;
            OutputButton.IsChecked = false;
        };
        _output.Show();
        OutputButton.IsChecked = true;
        Activate(); // keyboard stays with the controls window
        UpdateStatus($"Second screen on {display.Describe(_displays.ToList().IndexOf(display) + 1)}  (Ctrl+D to close)");
    }

    private Matrix FromDevice() =>
        PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;

    private void OnOutputScreenChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingOutputOptions || OutputScreenBox.SelectedIndex < 0 || OutputScreenBox.SelectedIndex >= _displays.Count) return;
        var display = _displays[OutputScreenBox.SelectedIndex];
        _settings.OutputDisplayId = display.Id;
        _output?.MoveTo(display, FromDevice());
    }

    private void OnOutputMirrorChanged(object sender, RoutedEventArgs e)
    {
        _settings.OutputMirrorHorizontal = OutputMirrorHBox.IsChecked == true;
        _settings.OutputMirrorVertical = OutputMirrorVBox.IsChecked == true;
        _output?.SetMirror(_settings.OutputMirrorHorizontal, _settings.OutputMirrorVertical);
    }
}
