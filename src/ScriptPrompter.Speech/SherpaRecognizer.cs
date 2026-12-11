using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;
using SherpaOnnx;

namespace ScriptPrompter.Speech;

/// <summary>Where the streaming model files are and how to run them.</summary>
public sealed record SherpaModelOptions
{
    /// <summary>Folder holding encoder, decoder, joiner (.onnx) and tokens.txt for a streaming transducer model.</summary>
    public required string ModelDirectory { get; init; }

    /// <summary>Use the int8-quantised files when present: about 4x smaller and faster, slightly less accurate.</summary>
    public bool PreferInt8 { get; init; } = true;

    public int NumThreads { get; init; } = 2;

    /// <summary>Silence after speech that ends an utterance (seconds).</summary>
    public float EndpointSilence { get; init; } = 0.8f;

    /// <summary>Longest utterance before a forced endpoint (seconds).</summary>
    public float MaxUtterance { get; init; } = 10f;
}

/// <summary>
/// Streaming speech recogniser on sherpa-onnx (zipformer transducer). Fully offline.
/// Feed 16 kHz audio; it raises growing partial results and a final at each endpoint.
/// Event times are on the audio clock (seconds of audio fed so far), so recorded fixtures
/// can be replayed faster than real time and still measure the model's own latency.
/// </summary>
public sealed class SherpaRecognizer : IRecognizer
{
    private readonly OnlineRecognizer _recognizer;
    private readonly OnlineStream _stream;
    private long _samplesFed;
    private double _segmentStart;
    private string _lastText = "";

    public SherpaRecognizer(SherpaModelOptions options)
    {
        string Find(string prefix)
        {
            var files = Directory.GetFiles(options.ModelDirectory, prefix + "*.onnx");
            var pick = files.FirstOrDefault(f => f.Contains(".int8.", StringComparison.Ordinal) == options.PreferInt8) ?? files.FirstOrDefault();
            return pick ?? throw new FileNotFoundException($"No {prefix}*.onnx in {options.ModelDirectory}");
        }

        var config = new OnlineRecognizerConfig();
        config.FeatConfig.SampleRate = WavFile.SpeechSampleRate;
        config.FeatConfig.FeatureDim = 80;
        config.ModelConfig.Transducer.Encoder = Find("encoder");
        config.ModelConfig.Transducer.Decoder = Find("decoder");
        config.ModelConfig.Transducer.Joiner = Find("joiner");
        config.ModelConfig.Tokens = Path.Combine(options.ModelDirectory, "tokens.txt");
        config.ModelConfig.NumThreads = options.NumThreads;
        config.ModelConfig.Provider = "cpu";
        config.ModelConfig.Debug = 0;
        config.DecodingMethod = "greedy_search";
        config.EnableEndpoint = 1;
        config.Rule1MinTrailingSilence = 2.4f;
        config.Rule2MinTrailingSilence = options.EndpointSilence;
        config.Rule3MinUtteranceLength = options.MaxUtterance;

        var dir = new DirectoryInfo(Path.TrimEndingDirectorySeparator(options.ModelDirectory));
        ModelName = (dir.ResolveLinkTarget(returnFinalTarget: true)?.Name ?? dir.Name)
            + (config.ModelConfig.Transducer.Encoder.Contains(".int8.", StringComparison.Ordinal) ? " (int8)" : "");
        _recognizer = new OnlineRecognizer(config);
        _stream = _recognizer.CreateStream();
    }

    public event EventHandler<RecognitionEvent>? Recognized;

    /// <summary>Model folder name, for reports.</summary>
    public string ModelName { get; }

    /// <summary>Seconds of audio fed so far.</summary>
    public double AudioTime => (double)_samplesFed / WavFile.SpeechSampleRate;

    public void AcceptSamples(ReadOnlySpan<float> samples)
    {
        _stream.AcceptWaveform(WavFile.SpeechSampleRate, samples.ToArray());
        _samplesFed += samples.Length;
        DecodeAvailable();
    }

    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        // Pad with silence so the model emits its last words, then close the utterance.
        AcceptSamples(new float[WavFile.SpeechSampleRate]);
        var result = _recognizer.GetResult(_stream);
        Emit(result, isFinal: true);
        _recognizer.Reset(_stream);
        return Task.CompletedTask;
    }

    private void DecodeAvailable()
    {
        while (_recognizer.IsReady(_stream)) _recognizer.Decode(_stream);

        var result = _recognizer.GetResult(_stream);
        if (result.Text != _lastText) Emit(result, isFinal: false);

        if (_recognizer.IsEndpoint(_stream))
        {
            Emit(result, isFinal: true);
            _recognizer.Reset(_stream);
            _segmentStart = AudioTime;
            _lastText = "";
        }
    }

    private void Emit(OnlineRecognizerResult result, bool isFinal)
    {
        _lastText = result.Text;
        var words = ToWords(result.Tokens, result.Timestamps, _segmentStart, AudioTime);
        if (words.Count == 0) return;
        Recognized?.Invoke(this, new RecognitionEvent(AudioTime, words, isFinal));
    }

    /// <summary>
    /// Joins BPE tokens ("▁HEL", "LO") into normalised words with times. A token starting with
    /// "▁" begins a new word.
    /// </summary>
    internal static List<RecognizedWord> ToWords(string[] tokens, float[] timestamps, double offset, double now)
    {
        var words = new List<RecognizedWord>();
        var current = new System.Text.StringBuilder();
        double start = 0;
        for (int i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            double t = offset + (i < timestamps.Length ? timestamps[i] : 0);
            bool newWord = token.StartsWith('▁') || token.StartsWith(' ');
            if (newWord && current.Length > 0)
            {
                AddWord(words, current.ToString(), start, t);
                current.Clear();
            }
            if (current.Length == 0) start = t;
            current.Append(token.TrimStart('▁', ' '));
        }
        if (current.Length > 0) AddWord(words, current.ToString(), start, now);
        return words;

        static void AddWord(List<RecognizedWord> list, string raw, double s, double e)
        {
            foreach (var w in TextNormalizer.NormalizeWord(raw)) list.Add(new RecognizedWord(w, s, Math.Max(s, e)));
        }
    }

    public ValueTask DisposeAsync()
    {
        _stream.Dispose();
        _recognizer.Dispose();
        return ValueTask.CompletedTask;
    }
}
