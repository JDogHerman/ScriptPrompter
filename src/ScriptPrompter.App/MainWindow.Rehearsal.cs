using System.Diagnostics;
using System.Windows;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>Rehearsal report wiring: feeds the recorder from the window's events and shows the report.</summary>
public partial class MainWindow
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private RehearsalRecorder? _recorder;
    private bool _reportShownForRun;
    private ReportWindow? _reportWindow;

    private static double Now => Clock.Elapsed.TotalSeconds;

    /// <summary>A new run: after loading a script or going back to the top.</summary>
    private void ResetRehearsal()
    {
        _recorder = _doc is null ? null : new RehearsalRecorder(_doc);
        _pace = _doc is null ? null : new PaceEstimator(_doc.Tokens.Count);
        _recovery = _doc is null ? null : new RecoveryHelper(_doc);
        _lastSure = _position;
        ClearRecovery();
        _reportShownForRun = false;
        if (_listening) _recorder?.Start(Now);
    }

    private void RehearsalStarted() => _recorder?.Start(Now);

    /// <summary>On pause after reaching the end of the script, the report opens by itself, once per run.</summary>
    private void RehearsalPaused()
    {
        if (_recorder is null) return;
        _recorder.Pause(Now);
        if (!_reportShownForRun && _doc is not null && _position >= _doc.Tokens.Count - 1)
        {
            _reportShownForRun = true;
            ShowReport();
        }
    }

    private void RehearsalPosition(AlignmentUpdate update)
    {
        if (_recorder is null) return;
        _recorder.OnPosition(update.Position, update.State, Now);
        _pace?.Add(_recorder.ReadingSeconds, update.Position);
    }

    private void RehearsalSeek(int position)
    {
        _recorder?.OnSeek(position, Now);
        _pace?.Seek(position);
    }

    private void OnReport(object sender, RoutedEventArgs e) => ShowReport();

    private void ShowReport()
    {
        if (_doc is null || _recorder is null) return;
        var report = _recorder.Build(Now);
        if (report.IsEmpty)
        {
            UpdateStatus("Nothing to report yet: press Space and read some of the script first");
            return;
        }
        _reportWindow?.Close();
        _reportWindow = new ReportWindow(report, _doc, _scriptName, line =>
        {
            SeekToLine(line);
            Activate();
        })
        { Owner = this };
        _reportWindow.Closed += (_, _) => _reportWindow = null;
        _reportWindow.Show();
    }
}
