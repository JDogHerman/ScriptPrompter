using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>Pace and time cues in the status bar: words per minute, time left, and a nudge when running long.</summary>
public partial class MainWindow
{
    private PaceEstimator? _pace;
    private DispatcherTimer? _paceTimer;

    /// <summary>Sets up the target box and the once-a-second refresh, the first time the status is drawn.</summary>
    private void EnsurePaceTimer()
    {
        if (_paceTimer is not null) return;
        TargetBox.Text = FormatTarget(_settings.TargetSeconds);
        // Time left counts down while listening even between words, so tick once a second.
        _paceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _paceTimer.Tick += (_, _) =>
        {
            if (_listening) UpdatePace();
        };
        _paceTimer.Start();
    }

    private void UpdatePace()
    {
        EnsurePaceTimer();
        if (_doc is null || _pace is null)
        {
            PaceText.Text = "";
            return;
        }
        _recorder?.Tick(Now);
        var cue = _pace.Cue(_position, _recorder?.ListenSeconds ?? 0, _settings.TargetSeconds);
        PaceText.Text = PaceEstimator.Describe(cue);
        PaceText.Foreground = new SolidColorBrush(cue.Level switch
        {
            TimeCueLevel.RunningLong => Color.FromRgb(0xE8, 0xB3, 0x3C),
            TimeCueLevel.RunningShort => Color.FromRgb(0x7F, 0xB5, 0xEC),
            TimeCueLevel.OnTime => Color.FromRgb(0x7C, 0xC4, 0x7F),
            _ => Color.FromRgb(0xCC, 0xCC, 0xCC),
        });
    }

    private static string FormatTarget(double? seconds) =>
        seconds is > 0 and double s ? RehearsalReportText.Duration(s) : "";

    private void OnTargetKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        OnTargetChanged(sender, e);
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void OnTargetChanged(object sender, RoutedEventArgs e)
    {
        if (PaceEstimator.TryParseDuration(TargetBox.Text, out var seconds))
        {
            _settings.TargetSeconds = seconds;
            TargetBox.Text = FormatTarget(seconds);
            TargetBox.ClearValue(Control.BorderBrushProperty);
            UpdatePace();
        }
        else
        {
            TargetBox.BorderBrush = Brushes.IndianRed;
            TargetBox.ToolTip = "Type minutes (5), minutes and seconds (4:30), or leave blank for no target.";
        }
    }
}
