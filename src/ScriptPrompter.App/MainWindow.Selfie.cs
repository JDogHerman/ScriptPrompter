using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptPrompter.Core.Display;
using ScriptPrompter.Core.Recording;

namespace ScriptPrompter.App;

/// <summary>
/// Selfie mode: the text in a narrow column just under the webcam so the speaker keeps eye contact,
/// a camera preview, and recording of camera and microphone to a local video file. Off until the
/// speaker turns it on; nothing is sent anywhere. Layout and recording choices are in Core
/// (<see cref="SelfieLayout"/>, <see cref="RecordingPlan"/>); the camera is <see cref="CameraRecorder"/>.
/// </summary>
public partial class MainWindow
{
    private static readonly string[] CameraPositionNames = ["At the top, in the middle", "At the top left", "At the top right"];

    private CameraRecorder? _camera;
    private Task? _cameraOpening;
    private bool _recordBusy;
    private bool _fillingCameraOptions;
    private string? _cameraError;
    private string? _lastSaved;
    private DateTime _recordStarted;
    private DateTime _savedShownUntil;
    private WriteableBitmap? _previewBitmap;
    private IReadOnlyList<(string Id, string Name)> _cameras = [];
    private readonly DispatcherTimer _recordTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private string RecordFolder => string.IsNullOrWhiteSpace(_settings.RecordFolder) ? AppSettings.DefaultRecordFolder : _settings.RecordFolder;

    private bool IsRecording => _camera?.IsRecording == true;

    private void InitSelfie()
    {
        _fillingCameraOptions = true;
        SelfieBox.IsChecked = _settings.SelfieMode;
        CameraPositionBox.ItemsSource = CameraPositionNames;
        CameraPositionBox.SelectedIndex = Math.Clamp((int)_settings.CameraPosition, 0, CameraPositionNames.Length - 1);
        _settings.SelfieColumnFraction = SelfieLayout.ClampColumnFraction(_settings.SelfieColumnFraction);
        _settings.SelfieReadingZone = SelfieLayout.ClampReadingZone(_settings.SelfieReadingZone);
        SelfieWidthSlider.Value = _settings.SelfieColumnFraction;
        SelfieZoneSlider.Value = _settings.SelfieReadingZone;
        PreviewBox.IsChecked = _settings.ShowCameraPreview;
        PreviewMirrorBox.IsChecked = _settings.MirrorCameraPreview;
        RecordOnStartBox.IsChecked = _settings.RecordOnStart;
        _fillingCameraOptions = false;
        ShowSelfieValues();
        ShowRecordFolder();
        ApplyPreviewMirror();

        _recordTimer.Tick += (_, _) => UpdateRecordingLight();
        SelfiePopup.Opened += async (_, _) =>
        {
            await RefreshCameraListAsync();
            UpdateCameraPanel();
        };
        Deactivated += (_, _) => SelfieButton.IsChecked = false;
        LocationChanged += (_, _) => SelfieButton.IsChecked = false;
        Loaded += (_, _) =>
        {
            if (_settings.SelfieMode) _ = OpenCameraAsync();
        };
        UpdateSelfieControls();
    }

    // ---------------------------------------------------------------- layout

    /// <summary>Left and right text margins: a column under the camera in selfie mode, else the usual side margins.</summary>
    private (double Left, double Right) SideMargins()
    {
        double width = PrompterArea.ActualWidth;
        if (_settings.SelfieMode) return SelfieLayout.Margins(width, _settings.SelfieColumnFraction, _settings.CameraPosition);
        double side = PrompterLayout.SideMargin(width, _settings.MarginFraction);
        return (side, side);
    }

    /// <summary>Where the line being read sits, as a fraction of the height: near the top, under the camera, in selfie mode.</summary>
    private double ReadingZoneFraction =>
        _settings.SelfieMode ? SelfieLayout.ClampReadingZone(_settings.SelfieReadingZone) : _settings.ReadingZone;

    private void ApplySelfieLayout()
    {
        ApplyMargins();
        LayoutReadingZone();
    }

    private void OnSelfieToggled(object sender, RoutedEventArgs e)
    {
        _settings.SelfieMode = SelfieBox.IsChecked == true;
        _settings.Save();
        ApplySelfieLayout();
        if (_settings.SelfieMode) _ = OpenCameraAsync();
        else _ = CloseCameraAsync();
        UpdateSelfieControls();
    }

    private void OnSelfieLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingCameraOptions || CameraPositionBox.SelectedIndex < 0) return;
        _settings.CameraPosition = (CameraPosition)CameraPositionBox.SelectedIndex;
        ApplySelfieLayout();
    }

    private void OnSelfieSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_fillingCameraOptions || !IsInitialized) return;
        _settings.SelfieColumnFraction = SelfieLayout.ClampColumnFraction(Math.Round(SelfieWidthSlider.Value, 2));
        _settings.SelfieReadingZone = SelfieLayout.ClampReadingZone(Math.Round(SelfieZoneSlider.Value, 2));
        ShowSelfieValues();
        ApplySelfieLayout();
    }

    private void ShowSelfieValues()
    {
        SelfieWidthText.Text = $"{_settings.SelfieColumnFraction:P0}";
        SelfieZoneText.Text = $"{_settings.SelfieReadingZone:P0}";
    }

    // ---------------------------------------------------------------- camera

    private async Task RefreshCameraListAsync()
    {
        try
        {
            _cameras = await CameraRecorder.ListCamerasAsync();
        }
        catch (Exception ex)
        {
            // Device listing can fail on stripped-down Windows editions; selfie mode then says no camera.
            Debug.WriteLine(ex);
            _cameras = [];
        }
        _fillingCameraOptions = true;
        CameraBox.ItemsSource = _cameras.Count == 0 ? new[] { "No camera found" } : _cameras.Select(c => c.Name).ToArray();
        int index = _cameras.ToList().FindIndex(c => c.Id == _settings.CameraDeviceId);
        CameraBox.SelectedIndex = Math.Max(0, index);
        _fillingCameraOptions = false;
    }

    private async void OnCamerasOpening(object? sender, EventArgs e) => await RefreshCameraListAsync();

    private async void OnCameraChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingCameraOptions || CameraBox.SelectedIndex < 0 || CameraBox.SelectedIndex >= _cameras.Count) return;
        string id = _cameras[CameraBox.SelectedIndex].Id;
        if (id == _settings.CameraDeviceId) return;
        _settings.CameraDeviceId = id;
        await ReopenCameraAsync();
    }

    /// <summary>The tracking microphone's name, so the recording uses the same one; null for the Windows default.</summary>
    private string? TrackingMicName()
    {
        if (_settings.MicrophoneDevice < 0 || MicBox.Tag is not IReadOnlyList<(int Number, string Name)> devices) return null;
        return devices.FirstOrDefault(d => d.Number == _settings.MicrophoneDevice).Name;
    }

    /// <summary>Opens the camera if selfie mode is on; safe to call again while it is opening.</summary>
    private Task OpenCameraAsync()
    {
        if (_camera is not null) return Task.CompletedTask;
        if (_cameraOpening is { IsCompleted: false } opening) return opening;
        return _cameraOpening = OpenCameraCoreAsync();
    }

    private async Task OpenCameraCoreAsync()
    {
        try
        {
            if (_camera is not null) return;
            _cameraError = null;
            CameraText.Text = "Starting the camera…";
            await RefreshCameraListAsync();
            if (_cameras.Count == 0)
            {
                _cameraError = "No camera found. Plug in a webcam, then turn selfie mode off and on.";
                return;
            }
            string id = _cameras.Any(c => c.Id == _settings.CameraDeviceId) ? _settings.CameraDeviceId! : _cameras[0].Id;
            var camera = new CameraRecorder();
            camera.FrameArrived += (pixels, width, height) => ShowFrame(camera, pixels, width, height);
            camera.Failed += message => Dispatcher.BeginInvoke(() => OnCameraFailed(camera, message));
            try
            {
                await camera.OpenAsync(id, TrackingMicName(), _settings.RecordHeight, _settings.RecordFrameRate);
            }
            catch (UnauthorizedAccessException)
            {
                await camera.DisposeAsync();
                _cameraError = "Windows is blocking the camera. Open Settings, Privacy & security, Camera, and turn on \"Let desktop apps access your camera\".";
                return;
            }
            catch (Exception ex)
            {
                await camera.DisposeAsync();
                _cameraError = $"The camera could not be started. It may be in use by another app.\n{ex.Message}";
                return;
            }
            if (!_settings.SelfieMode)
            {
                await camera.DisposeAsync(); // turned off while it was starting
                return;
            }
            _camera = camera;
        }
        finally
        {
            UpdateCameraPanel();
            UpdateSelfieControls();
        }
    }

    private async Task CloseCameraAsync()
    {
        if (_cameraOpening is { } opening) await opening;
        if (_camera is not { } camera) return;
        if (camera.IsRecording) await StopRecordingAsync();
        _camera = null;
        _recordTimer.Stop();
        await camera.DisposeAsync();
        _previewBitmap = null;
        CameraPreview.Source = null;
        UpdateCameraPanel();
        UpdateSelfieControls();
    }

    /// <summary>Applies a new camera, format or microphone. Not while recording: the take would be cut.</summary>
    private async Task ReopenCameraAsync()
    {
        if (!_settings.SelfieMode || IsRecording) return;
        await CloseCameraAsync();
        await OpenCameraAsync();
    }

    private async void OnCameraFailed(CameraRecorder camera, string message)
    {
        if (!ReferenceEquals(camera, _camera)) return;
        bool wasRecording = camera.IsRecording;
        string? saved = camera.RecordingPath;
        _camera = null;
        _recordTimer.Stop();
        try
        {
            await camera.DisposeAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
        _cameraError = $"The camera stopped: {message}";
        UpdateCameraPanel();
        UpdateSelfieControls();
        if (wasRecording)
            MessageBox.Show(this, $"The camera stopped while recording:\n{message}\n\nWhat was recorded so far is in {saved}.",
                "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Copies a preview frame into the thumbnail on the window's thread.</summary>
    private void ShowFrame(CameraRecorder camera, byte[] pixels, int width, int height)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            try
            {
                if (!ReferenceEquals(camera, _camera) || CameraPreviewFrame.Visibility != Visibility.Visible) return;
                if (_previewBitmap is null || _previewBitmap.PixelWidth != width || _previewBitmap.PixelHeight != height)
                {
                    _previewBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                    CameraPreview.Source = _previewBitmap;
                }
                _previewBitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
            }
            finally
            {
                camera.FrameShown();
            }
        });
    }

    private void OnPreviewOptionChanged(object sender, RoutedEventArgs e)
    {
        _settings.ShowCameraPreview = PreviewBox.IsChecked == true;
        _settings.MirrorCameraPreview = PreviewMirrorBox.IsChecked == true;
        ApplyPreviewMirror();
        UpdateSelfieControls();
    }

    private void ApplyPreviewMirror() =>
        CameraPreview.RenderTransform = _settings.MirrorCameraPreview ? new ScaleTransform(-1, 1) : Transform.Identity;

    private void OnExposureChanged(object sender, RoutedEventArgs e)
    {
        if (_fillingCameraOptions || _camera is null) return;
        bool auto = ExposureAutoBox.IsChecked == true;
        _camera.SetExposure(auto, ExposureSlider.Value);
        ExposureSlider.IsEnabled = _camera.Exposure.Supported && !auto;
    }

    private void OnFocusChanged(object sender, RoutedEventArgs e)
    {
        if (_fillingCameraOptions || _camera is null) return;
        bool auto = FocusAutoBox.IsChecked == true;
        _camera.SetFocus(auto, FocusSlider.Value);
        FocusSlider.IsEnabled = _camera.Focus.Supported && !auto;
    }

    private async void OnVideoFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingCameraOptions) return;
        if (ResolutionBox.SelectedItem is ComboBoxItem { Tag: int height }) _settings.RecordHeight = height;
        if (ReferenceEquals(sender, ResolutionBox))
        {
            FillFrameRates(); // the new height may not offer the old rate
        }
        if (FrameRateBox.SelectedItem is ComboBoxItem { Tag: int rate }) _settings.RecordFrameRate = rate;
        if (_camera?.Current is VideoFormat current && current.Height == _settings.RecordHeight
            && Math.Round(current.FrameRate) == Math.Round(_settings.RecordFrameRate)) return;
        await ReopenCameraAsync();
    }

    private void FillFrameRates()
    {
        bool filling = _fillingCameraOptions;
        _fillingCameraOptions = true;
        var formats = _camera?.Formats ?? [];
        var rates = RecordingPlan.FrameRates(formats, _settings.RecordHeight);
        FrameRateBox.ItemsSource = rates.Select(r => new ComboBoxItem { Content = $"{r} fps", Tag = r }).ToList();
        int wanted = (int)Math.Round(_camera?.Current?.FrameRate ?? _settings.RecordFrameRate);
        int index = rates.ToList().IndexOf(wanted);
        if (index < 0 && rates.Count > 0) index = rates.Select((r, i) => (Math.Abs(r - wanted), i)).Min().Item2;
        FrameRateBox.SelectedIndex = index;
        _fillingCameraOptions = filling;
    }

    // ---------------------------------------------------------------- recording

    private void OnRecordClicked(object sender, RoutedEventArgs e) => ToggleRecording();

    private void ToggleRecording()
    {
        if (IsRecording) _ = StopRecordingAsync();
        else _ = StartRecordingAsync();
    }

    /// <summary>Start was pressed: in selfie mode the take starts with the reading, unless the speaker turned that off.</summary>
    private void SelfieStarted()
    {
        if (_settings.SelfieMode && _settings.RecordOnStart && !IsRecording) _ = StartRecordingAsync();
    }

    private async Task StartRecordingAsync()
    {
        if (!_settings.SelfieMode)
        {
            UpdateStatus("Turn on selfie mode to record (Selfie & record)");
            return;
        }
        if (_recordBusy) return;
        _recordBusy = true;
        try
        {
            await OpenCameraAsync();
            if (_camera is not { IsRecording: false } camera)
            {
                if (_camera is null) UpdateStatus(_cameraError ?? "The camera is not available");
                return;
            }
            string path = await camera.StartRecordingAsync(RecordFolder, RecordingPlan.FileName(_scriptName, DateTime.Now));
            _recordStarted = DateTime.UtcNow;
            _recordTimer.Start();
            UpdateStatus($"Recording to {Path.GetFileName(path)}  (F9 stops)");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Recording could not start:\n{ex.Message}\n\nFolder: {RecordFolder}", "ScriptPrompter",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _recordBusy = false;
            UpdateCameraPanel();
            UpdateSelfieControls();
        }
    }

    private async Task StopRecordingAsync()
    {
        if (_camera is not { IsRecording: true } camera || _recordBusy) return;
        _recordBusy = true;
        try
        {
            string? path = await camera.StopRecordingAsync();
            if (path is not null)
            {
                _lastSaved = path;
                _savedShownUntil = DateTime.UtcNow.AddSeconds(5);
                UpdateStatus($"Saved {Path.GetFileName(path)} in {Path.GetDirectoryName(path)}");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"The recording did not finish cleanly:\n{ex.Message}", "ScriptPrompter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _recordBusy = false;
            UpdateCameraPanel();
            UpdateSelfieControls();
        }
    }

    private void UpdateRecordingLight()
    {
        if (IsRecording)
        {
            RecordingText.Text = $"REC  {RecordingPlan.Elapsed(DateTime.UtcNow - _recordStarted)}";
            RecordingLight.Visibility = Visibility.Visible;
        }
        else if (_lastSaved is not null && DateTime.UtcNow < _savedShownUntil)
        {
            RecordingText.Text = $"Saved {Path.GetFileName(_lastSaved)}";
            RecordingLight.Visibility = Visibility.Visible;
        }
        else
        {
            RecordingLight.Visibility = Visibility.Collapsed;
            _recordTimer.Stop();
        }
    }

    private void OnRecordFolderChange(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Save recordings in", InitialDirectory = Directory.Exists(RecordFolder) ? RecordFolder : "" };
        if (dialog.ShowDialog(this) != true) return;
        _settings.RecordFolder = dialog.FolderName;
        _settings.Save();
        ShowRecordFolder();
    }

    private void OnRecordFolderOpen(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(RecordFolder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{RecordFolder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            CameraText.Text = $"Could not open {RecordFolder}: {ex.Message}";
        }
    }

    private void ShowRecordFolder()
    {
        RecordFolderText.Text = RecordFolder;
        RecordFolderText.ToolTip = RecordFolder;
    }

    private void OnRecordOnStartChanged(object sender, RoutedEventArgs e) => _settings.RecordOnStart = RecordOnStartBox.IsChecked == true;

    // ---------------------------------------------------------------- panel and toolbar

    /// <summary>Record button, preview and recording light follow selfie mode and the camera.</summary>
    private void UpdateSelfieControls()
    {
        bool on = _settings.SelfieMode;
        RecordButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        RecordButton.IsEnabled = _camera is not null && !_recordBusy;
        RecordButton.Content = IsRecording ? "■ Stop recording (F9)" : "● Record (F9)";
        CameraPreviewFrame.Visibility = on && _camera is not null && _settings.ShowCameraPreview ? Visibility.Visible : Visibility.Collapsed;
        bool locked = IsRecording; // changing camera or format mid-take would cut the recording
        CameraBox.IsEnabled = !locked;
        ResolutionBox.IsEnabled = !locked && _camera is not null;
        FrameRateBox.IsEnabled = !locked && _camera is not null;
        SelfieButton.Content = IsRecording ? "● Selfie & record ▾" : "Selfie & record ▾";
        if (IsRecording || DateTime.UtcNow < _savedShownUntil) _recordTimer.Start();
        UpdateRecordingLight();
    }

    /// <summary>Fills the camera options from what the open camera supports.</summary>
    private void UpdateCameraPanel()
    {
        _fillingCameraOptions = true;
        try
        {
            var camera = _camera;
            var formats = camera?.Formats ?? [];
            var heights = RecordingPlan.Heights(formats);
            ResolutionBox.ItemsSource = heights.Select(h => new ComboBoxItem { Content = $"{h}p", Tag = h }).ToList();
            ResolutionBox.SelectedIndex = heights.ToList().IndexOf(camera?.Current?.Height ?? _settings.RecordHeight);
            FillFrameRates();

            ShowSetting(camera?.Exposure, ExposureSlider, ExposureAutoBox);
            ShowSetting(camera?.Focus, FocusSlider, FocusAutoBox);

            if (!_settings.SelfieMode) CameraText.Text = "Turn on selfie mode to use the camera and record.";
            else if (_cameraError is not null) CameraText.Text = _cameraError;
            else if (camera is null) CameraText.Text = "Starting the camera…";
            else
            {
                string format = camera.Current is VideoFormat f ? $"{f.Width}×{f.Height}, {Math.Round(f.FrameRate)} fps" : "camera's own format";
                string sound = camera.HasAudio ? "with sound from the microphone" : "no microphone found, video only";
                string state = IsRecording ? $"Recording to {Path.GetFileName(camera.RecordingPath)}" : "Camera on";
                string saved = !IsRecording && _lastSaved is not null ? $"\nLast saved: {Path.GetFileName(_lastSaved)}" : "";
                CameraText.Text = $"{state}: {format}, {sound}. Files are saved on this computer only.{saved}";
            }
        }
        finally
        {
            _fillingCameraOptions = false;
        }
    }

    private static void ShowSetting(CameraSetting? setting, Slider slider, CheckBox auto)
    {
        if (setting is not { Supported: true })
        {
            slider.IsEnabled = false;
            auto.IsEnabled = false;
            auto.IsChecked = true;
            slider.ToolTip = "This camera does not offer this setting";
            return;
        }
        slider.Minimum = setting.Min;
        slider.Maximum = Math.Max(setting.Max, setting.Min + 1e-6);
        slider.SmallChange = setting.Step > 0 ? setting.Step : (setting.Max - setting.Min) / 100;
        slider.LargeChange = slider.SmallChange * 10;
        slider.Value = Math.Clamp(setting.Value, setting.Min, setting.Max);
        auto.IsEnabled = setting.AutoSupported;
        auto.IsChecked = setting.Auto;
        slider.IsEnabled = !setting.Auto;
        slider.ToolTip = null;
    }
}
