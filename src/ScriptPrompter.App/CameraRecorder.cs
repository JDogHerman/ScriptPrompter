using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using ScriptPrompter.Core.Recording;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace ScriptPrompter.App;

/// <summary>A camera setting such as exposure or focus, as far as the camera allows it.</summary>
public sealed record CameraSetting(bool Supported, bool AutoSupported, double Min, double Max, double Step, bool Auto, double Value);

/// <summary>
/// The webcam for selfie mode, through Windows.Media.Capture: a small preview for the window and
/// MP4 recording of camera and microphone to a local folder. Nothing leaves the computer.
/// </summary>
public sealed class CameraRecorder : IAsyncDisposable
{
    /// <summary>Preview frames are scaled to this width; the window only shows a thumbnail.</summary>
    private const uint PreviewWidth = 480;

    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private byte[] _frame = [];
    private int _framePending;
    private List<(VideoFormat Format, VideoEncodingProperties Properties)> _formats = [];

    public IReadOnlyList<VideoFormat> Formats => [.. _formats.Select(f => f.Format)];

    public VideoFormat? Current { get; private set; }

    public bool HasAudio { get; private set; }

    public bool IsRecording { get; private set; }

    public string? RecordingPath { get; private set; }

    /// <summary>A preview frame (BGRA, top-down), raised on a capture thread. Call <see cref="FrameShown"/> when done with it.</summary>
    public event Action<byte[], int, int>? FrameArrived;

    /// <summary>The camera stopped or recording failed; raised on any thread.</summary>
    public event Action<string>? Failed;

    public static async Task<IReadOnlyList<(string Id, string Name)>> ListCamerasAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return [.. devices.Where(d => d.IsEnabled).Select(d => (d.Id, d.Name))];
    }

    /// <summary>The recording microphone that is the tracking one (by its WinMM name), or null for the Windows default.</summary>
    private static async Task<string?> FindMicrophoneAsync(string? trackingName)
    {
        var devices = (await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture)).Where(d => d.IsEnabled).ToList();
        if (devices.Count == 0) return null;
        int? match = RecordingPlan.MatchMicrophone([.. devices.Select(d => d.Name)], trackingName);
        return match is int i ? devices[i].Id : MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Default);
    }

    /// <summary>Opens the camera (and microphone for recording) and starts the preview.</summary>
    public async Task OpenAsync(string? cameraId, string? trackingMicName, int wantedHeight, double wantedFrameRate)
    {
        string? micId = null;
        try { micId = await FindMicrophoneAsync(trackingMicName); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException) { }

        var capture = new MediaCapture();
        var settings = new MediaCaptureInitializationSettings
        {
            StreamingCaptureMode = string.IsNullOrEmpty(micId) ? StreamingCaptureMode.Video : StreamingCaptureMode.AudioAndVideo,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            SharingMode = MediaCaptureSharingMode.ExclusiveControl,
        };
        if (!string.IsNullOrEmpty(cameraId)) settings.VideoDeviceId = cameraId;
        if (!string.IsNullOrEmpty(micId)) settings.AudioDeviceId = micId;
        try
        {
            await capture.InitializeAsync(settings);
        }
        catch
        {
            capture.Dispose();
            throw;
        }
        _capture = capture;
        HasAudio = settings.StreamingCaptureMode == StreamingCaptureMode.AudioAndVideo;
        capture.Failed += (_, e) => Failed?.Invoke(e.Message);
        capture.RecordLimitationExceeded += async _ =>
        {
            await StopRecordingAsync();
            Failed?.Invoke("Recording stopped: the file reached the size Windows allows for one recording.");
        };

        // Recording format: what the speaker asked for, or the closest the camera has.
        _formats = [.. capture.VideoDeviceController.GetAvailableMediaStreamProperties(MediaStreamType.VideoRecord)
            .OfType<VideoEncodingProperties>()
            .Where(p => p.FrameRate.Denominator != 0)
            .Select(p => (new VideoFormat((int)p.Width, (int)p.Height, (double)p.FrameRate.Numerator / p.FrameRate.Denominator), p))];
        if (RecordingPlan.Choose(_formats.Select(f => f.Format), wantedHeight, wantedFrameRate) is VideoFormat chosen)
        {
            var properties = _formats.Where(f => f.Format == chosen).Select(f => f.Properties)
                .OrderBy(p => SubtypeRank(p.Subtype)).First();
            await capture.VideoDeviceController.SetMediaStreamPropertiesAsync(MediaStreamType.VideoRecord, properties);
            Current = chosen;
        }

        await StartPreviewAsync(capture);
    }

    // Uncompressed formats are cheapest to encode from; MJPEG is how most USB webcams reach 1080p30.
    private static int SubtypeRank(string subtype) => subtype.ToUpperInvariant() switch
    {
        "NV12" => 0,
        "YUY2" => 1,
        "MJPG" => 2,
        _ => 3,
    };

    private async Task StartPreviewAsync(MediaCapture capture)
    {
        // A camera with its own preview stream keeps it; otherwise the frames come from the record stream.
        var sources = capture.FrameSources.Values.Where(s => s.Info.SourceKind == MediaFrameSourceKind.Color).ToList();
        var source = sources.FirstOrDefault(s => s.Info.MediaStreamType == MediaStreamType.VideoPreview)
            ?? sources.FirstOrDefault(s => s.Info.MediaStreamType == MediaStreamType.VideoRecord)
            ?? sources.FirstOrDefault();
        if (source is null) return;

        var format = source.CurrentFormat;
        uint width = format?.VideoFormat.Width ?? 0, height = format?.VideoFormat.Height ?? 0;
        var size = width > 0 && height > 0
            ? new BitmapSize { Width = Math.Min(width, PreviewWidth), Height = (uint)Math.Round(height * (double)Math.Min(width, PreviewWidth) / width) }
            : new BitmapSize { Width = PreviewWidth, Height = PreviewWidth * 9 / 16 };
        _reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8, size);
        _reader.FrameArrived += OnFrameArrived;
        await _reader.StartAsync();
    }

    private void OnFrameArrived(MediaFrameReader reader, MediaFrameArrivedEventArgs args)
    {
        // Drop frames while the window is still drawing the last one.
        if (Interlocked.CompareExchange(ref _framePending, 1, 0) != 0) return;
        bool raised = false;
        try
        {
            using var frame = reader.TryAcquireLatestFrame();
            var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (bitmap is null) return;
            using var bgra = bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8
                ? SoftwareBitmap.Copy(bitmap)
                : SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
            bitmap.Dispose();
            int length = bgra.PixelWidth * bgra.PixelHeight * 4;
            if (_frame.Length != length) _frame = new byte[length];
            bgra.CopyToBuffer(_frame.AsBuffer());
            raised = FrameArrived is not null;
            FrameArrived?.Invoke(_frame, bgra.PixelWidth, bgra.PixelHeight);
        }
        catch (Exception ex) when (ex is COMException or ObjectDisposedException or ArgumentException)
        {
            // A frame lost while the camera closes or changes format; the next one will do.
        }
        finally
        {
            if (!raised) Volatile.Write(ref _framePending, 0);
        }
    }

    /// <summary>The window has drawn the last frame; the next one may come.</summary>
    public void FrameShown() => Volatile.Write(ref _framePending, 0);

    public CameraSetting Exposure => Read(_capture?.VideoDeviceController.Exposure);

    public CameraSetting Focus => Read(_capture?.VideoDeviceController.Focus);

    public bool SetExposure(bool auto, double value) => Write(_capture?.VideoDeviceController.Exposure, auto, value);

    public bool SetFocus(bool auto, double value) => Write(_capture?.VideoDeviceController.Focus, auto, value);

    private static CameraSetting Read(MediaDeviceControl? control)
    {
        try
        {
            var caps = control?.Capabilities;
            if (control is null || caps is null || !caps.Supported) return new CameraSetting(false, false, 0, 1, 0, true, 0);
            bool auto = caps.AutoModeSupported && control.TryGetAuto(out bool a) && a;
            double value = control.TryGetValue(out double v) ? v : caps.Default;
            return new CameraSetting(true, caps.AutoModeSupported, caps.Min, caps.Max, caps.Step, auto, value);
        }
        catch (COMException)
        {
            return new CameraSetting(false, false, 0, 1, 0, true, 0);
        }
    }

    private static bool Write(MediaDeviceControl? control, bool auto, double value)
    {
        try
        {
            if (control is null || !control.Capabilities.Supported) return false;
            if (auto) return control.Capabilities.AutoModeSupported && control.TrySetAuto(true);
            if (control.Capabilities.AutoModeSupported) control.TrySetAuto(false);
            var caps = control.Capabilities;
            double v = Math.Clamp(value, caps.Min, caps.Max);
            if (caps.Step > 0) v = caps.Min + Math.Round((v - caps.Min) / caps.Step) * caps.Step;
            return control.TrySetValue(v);
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>Starts an MP4 recording (H.264 and AAC) in the folder; returns the file's path.</summary>
    public async Task<string> StartRecordingAsync(string folderPath, string fileName)
    {
        if (_capture is null) throw new InvalidOperationException("The camera is not open.");
        if (IsRecording) return RecordingPath!;
        Directory.CreateDirectory(folderPath);
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetFullPath(folderPath));
        var file = await folder.CreateFileAsync(fileName, CreationCollisionOption.GenerateUniqueName);
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        if (!HasAudio) profile.Audio = null;
        try
        {
            await _capture.StartRecordToStorageFileAsync(profile, file);
        }
        catch
        {
            try { await file.DeleteAsync(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { }
            throw;
        }
        IsRecording = true;
        RecordingPath = file.Path;
        return file.Path;
    }

    /// <summary>Stops and finishes the file so it plays; returns its path, or null if nothing was recording.</summary>
    public async Task<string?> StopRecordingAsync()
    {
        if (_capture is null || !IsRecording) return null;
        IsRecording = false;
        await _capture.StopRecordAsync();
        return RecordingPath;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopRecordingAsync();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
        }
        if (_reader is not null)
        {
            _reader.FrameArrived -= OnFrameArrived;
            try { await _reader.StopAsync(); }
            catch (Exception ex) when (ex is COMException or ObjectDisposedException) { }
            _reader.Dispose();
            _reader = null;
        }
        _capture?.Dispose();
        _capture = null;
    }
}
