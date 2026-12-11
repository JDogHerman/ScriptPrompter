namespace ScriptPrompter.Core.Recognition;

/// <summary>A word heard by the recogniser.</summary>
/// <param name="Text">Normalised word.</param>
/// <param name="Start">Seconds from the start of the session when the word began.</param>
/// <param name="End">Seconds from the start of the session when the word ended.</param>
/// <param name="Confidence">0 to 1, or 1 when the engine does not report it.</param>
public sealed record RecognizedWord(string Text, double Start, double End, double Confidence = 1.0);

/// <summary>
/// A recogniser update. Streaming engines send growing partial hypotheses for the
/// current utterance, then a final one. Each event carries the whole current utterance,
/// so the aligner can treat partials as tentative and finals as confirmed.
/// </summary>
/// <param name="Time">Seconds from session start when the event became available (includes engine latency).</param>
/// <param name="Words">Words of the current utterance so far.</param>
/// <param name="IsFinal">True once the engine will not revise these words.</param>
public sealed record RecognitionEvent(double Time, IReadOnlyList<RecognizedWord> Words, bool IsFinal);

/// <summary>
/// Common interface for speech engines (sherpa-onnx, Whisper.net, the fake used in tests).
/// Implementations raise <see cref="Recognized"/> on any thread; consumers marshal as needed.
/// </summary>
public interface IRecognizer : IAsyncDisposable
{
    event EventHandler<RecognitionEvent>? Recognized;

    /// <summary>Feeds 16 kHz mono PCM samples in the range -1 to 1.</summary>
    void AcceptSamples(ReadOnlySpan<float> samples);

    /// <summary>Flushes any buffered audio and emits final results.</summary>
    Task FlushAsync(CancellationToken cancellationToken = default);
}
