using NAudio.Wave;

namespace ScriptPrompter.App;

/// <summary>
/// Captures the chosen input (or the Windows default) as 16 kHz mono float samples, in 100 ms
/// buffers. Uses WinMM, which converts the device's native format for us.
/// </summary>
public sealed class MicrophoneSource : IDisposable
{
    private readonly WaveInEvent _waveIn;

    public MicrophoneSource(int deviceNumber)
    {
        _waveIn = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(16000, 16, 1),
            BufferMilliseconds = 100,
            NumberOfBuffers = 4,
        };
        _waveIn.DataAvailable += OnData;
        _waveIn.RecordingStopped += (_, e) => { if (e.Exception is not null) Failed?.Invoke(this, e.Exception); };
    }

    /// <summary>16 kHz mono samples in -1..1, raised on a capture thread.</summary>
    public event Action<float[]>? SamplesAvailable;

    /// <summary>Peak level 0..1 of the last buffer, for the meter.</summary>
    public event Action<float>? LevelChanged;

    public event EventHandler<Exception>? Failed;

    public static IReadOnlyList<(int Number, string Name)> ListDevices()
    {
        var list = new List<(int, string)> { (-1, "Windows default input") };
        for (int i = 0; i < WaveInEvent.DeviceCount; i++) list.Add((i, WaveInEvent.GetCapabilities(i).ProductName));
        return list;
    }

    public void Start() => _waveIn.StartRecording();

    public void Stop() => _waveIn.StopRecording();

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int count = e.BytesRecorded / 2;
        var samples = new float[count];
        float peak = 0;
        for (int i = 0; i < count; i++)
        {
            float s = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            samples[i] = s;
            peak = Math.Max(peak, Math.Abs(s));
        }
        SamplesAvailable?.Invoke(samples);
        LevelChanged?.Invoke(peak);
    }

    public void Dispose()
    {
        _waveIn.DataAvailable -= OnData;
        _waveIn.Dispose();
    }
}
