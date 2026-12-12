using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using ScriptPrompter.Core.Recognition;

namespace ScriptPrompter.Droid;

/// <summary>
/// Wraps a recogniser and measures how long it spends on each second of audio, so a live run
/// can show whether the phone keeps up (real-time factor under 1) and how that changes as it warms.
/// </summary>
internal sealed class TimingRecognizer : IRecognizer
{
    private readonly IRecognizer _inner;
    private long _busyTicks;
    private long _samples;

    public TimingRecognizer(IRecognizer inner)
    {
        _inner = inner;
        _inner.Recognized += Forward;
    }

    public event EventHandler<RecognitionEvent>? Recognized;

    public double AudioSeconds => Interlocked.Read(ref _samples) / 16000.0;

    public double BusySeconds => (double)Interlocked.Read(ref _busyTicks) / Stopwatch.Frequency;

    public void AcceptSamples(ReadOnlySpan<float> samples)
    {
        long start = Stopwatch.GetTimestamp();
        _inner.AcceptSamples(samples);
        Interlocked.Add(ref _busyTicks, Stopwatch.GetTimestamp() - start);
        Interlocked.Add(ref _samples, samples.Length);
    }

    public Task FlushAsync(CancellationToken cancellationToken = default) => _inner.FlushAsync(cancellationToken);

    public ValueTask DisposeAsync()
    {
        _inner.Recognized -= Forward;
        return _inner.DisposeAsync();
    }

    private void Forward(object? sender, RecognitionEvent e) => Recognized?.Invoke(this, e);
}
