using System.Windows;
using System.Windows.Threading;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.App;

/// <summary>
/// Auto-scroll fallback wiring (opt-in, under Text &amp; layout): when the microphone drops out, or in the
/// "goes quiet" mode when nothing is heard for a few seconds, the place keeps moving at the speaker's recent
/// pace until the voice is heard again. The decisions are in Core (<see cref="AutoScrollFallback"/>).
/// </summary>
public partial class MainWindow
{
    private readonly AutoScrollFallback _fallback = new();
    private readonly DispatcherTimer _fallbackTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private DateTime _nextMicRetry;

    /// <summary>Pace before the speaker's own is measured; the same typical pace the time cues assume.</summary>
    private const double DefaultFallbackPace = 150;

    private void InitFallback()
    {
        _fallback.Mode = _settings.AutoScrollFallback;
        _fallback.NoSpeechSeconds = Math.Clamp(_settings.FallbackQuietSeconds, 1, 30);
        FallbackBox.ItemsSource = new[]
        {
            "Off: only my voice moves the script",
            "Keep scrolling if the mic drops out",
            $"Also keep scrolling if I go quiet for {_fallback.NoSpeechSeconds:0} s",
        };
        FallbackBox.SelectedIndex = (int)_settings.AutoScrollFallback;
        _fallbackTimer.Tick += (_, _) => FallbackTick();
    }

    private void OnFallbackChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (FallbackBox.SelectedIndex < 0) return;
        _settings.AutoScrollFallback = (FallbackMode)FallbackBox.SelectedIndex;
        _fallback.Mode = _settings.AutoScrollFallback;
        if (_doc is not null) UpdateStatus();
    }

    private void FallbackStarted()
    {
        _fallback.Start(Now);
        _fallbackTimer.Start();
    }

    private void FallbackStopped()
    {
        _fallbackTimer.Stop();
        _fallback.Seek(Now);
    }

    private void FallbackAudio(float peak) => _fallback.Audio(Now, peak);

    private void FallbackHeard(RecognitionEvent e)
    {
        if (e.Words.Count > 0) _fallback.Heard(Now);
    }

    /// <summary>A position update from the tracker; forward moves are matched words.</summary>
    private void FallbackPosition(int before, int after)
    {
        if (after > before) _fallback.Matched(Now);
    }

    /// <summary>
    /// The microphone failed while listening. With the fallback on, keep going and try to reopen it every
    /// couple of seconds; returns false when the fallback is off and the caller should pause as before.
    /// </summary>
    private bool FallbackMicFailed()
    {
        if (!_listening || _fallback.Mode == FallbackMode.Off) return false;
        _fallback.MicFailed();
        _mic?.Dispose();
        _mic = null;
        LevelBar.Width = 0;
        _nextMicRetry = DateTime.UtcNow.AddSeconds(2);
        UpdateStatus();
        return true;
    }

    private void FallbackTick()
    {
        if (!_listening || _doc is null)
        {
            _fallbackTimer.Stop();
            return;
        }
        if (_mic is null && DateTime.UtcNow >= _nextMicRetry) RetryMicrophone();

        bool wasActive = _fallback.IsActive;
        double wpm = _pace?.MeasuredWordsPerMinute ?? DefaultFallbackPace;
        int? next = _fallback.Tick(Now, _position, _doc.Tokens.Count - 1, wpm);
        if (next is int position && position != _position)
        {
            _position = position;
            _session?.Seek(position);
            _recorder?.OnSeek(position, Now); // not heard, so not counted as read
            _pace?.Seek(position);
            RenderHighlights();
        }
        if (next is not null || wasActive != _fallback.IsActive) UpdateStatus();
    }

    private void RetryMicrophone()
    {
        _nextMicRetry = DateTime.UtcNow.AddSeconds(2);
        try
        {
            _mic = CreateMicrophone();
            _mic.Start();
        }
        catch (Exception ex) when (ex is NAudio.MmException or InvalidOperationException)
        {
            _mic?.Dispose();
            _mic = null;
        }
    }

    /// <summary>Status wording while the fallback is scrolling, or null when it is not.</summary>
    private string? FallbackStatus()
    {
        if (!_listening || !_fallback.IsActive) return null;
        double wpm = Math.Clamp(_pace?.MeasuredWordsPerMinute ?? DefaultFallbackPace, _fallback.MinWordsPerMinute, _fallback.MaxWordsPerMinute);
        string why = _fallback.Reason == FallbackReason.MicDropout
            ? (_mic is null ? "Microphone lost" : "No sound from the microphone")
            : "Not hearing you";
        return $"{why}: scrolling at {wpm:0} wpm until it hears you (Space to pause)";
    }
}
