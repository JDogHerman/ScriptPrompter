using System.Diagnostics;
using ScriptPrompter.Core.Recognition;

namespace ScriptPrompter.Speech;

/// <summary>Result of pushing a recording through a recogniser.</summary>
/// <param name="Events">Recogniser events, timed on the audio clock.</param>
/// <param name="AudioSeconds">Length of the recording.</param>
/// <param name="ProcessingSeconds">Wall-clock time spent; divide by AudioSeconds for the real-time factor.</param>
public sealed record ReplayResult(IReadOnlyList<RecognitionEvent> Events, double AudioSeconds, double ProcessingSeconds)
{
    /// <summary>Processing time per second of audio. Under 1 means faster than real time.</summary>
    public double RealTimeFactor => AudioSeconds <= 0 ? 0 : ProcessingSeconds / AudioSeconds;
}

/// <summary>Feeds a recording to a recogniser in small chunks, as a microphone would.</summary>
public static class AudioReplay
{
    /// <param name="recognizer">The engine.</param>
    /// <param name="samples">16 kHz mono audio.</param>
    /// <param name="chunkSeconds">Chunk size; 0.1 s matches a typical capture buffer.</param>
    public static async Task<ReplayResult> RunAsync(IRecognizer recognizer, float[] samples, double chunkSeconds = 0.1)
    {
        var events = new List<RecognitionEvent>();
        void Handler(object? sender, RecognitionEvent e) => events.Add(e);
        recognizer.Recognized += Handler;
        var clock = Stopwatch.StartNew();
        try
        {
            int chunk = (int)(WavFile.SpeechSampleRate * chunkSeconds);
            for (int i = 0; i < samples.Length; i += chunk)
            {
                recognizer.AcceptSamples(samples.AsSpan(i, Math.Min(chunk, samples.Length - i)));
            }
            await recognizer.FlushAsync().ConfigureAwait(false);
        }
        finally
        {
            recognizer.Recognized -= Handler;
        }
        return new ReplayResult(events, (double)samples.Length / WavFile.SpeechSampleRate, clock.Elapsed.TotalSeconds);
    }
}
