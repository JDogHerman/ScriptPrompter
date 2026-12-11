using System.Globalization;
using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Speech;

namespace ScriptPrompter.Eval;

/// <summary>Produces recogniser events for a fixture, from the fake recogniser or a real engine.</summary>
internal sealed class EventSource
{
    private readonly Func<Fixture, IReadOnlyList<RecognitionEvent>> _generate;
    private double _audioSeconds;
    private double _processingSeconds;

    private EventSource(string description, bool needsAudio, Func<EventSource, Fixture, IReadOnlyList<RecognitionEvent>> generate)
    {
        Description = description;
        NeedsAudio = needsAudio;
        _generate = f => generate(this, f);
    }

    public string Description { get; private set; }

    public bool NeedsAudio { get; }

    /// <summary>Processing seconds per audio second across all fixtures so far (real engines only).</summary>
    public double? RealTimeFactor => _audioSeconds > 0 ? _processingSeconds / _audioSeconds : null;

    public IReadOnlyList<RecognitionEvent> Generate(Fixture fixture) => _generate(fixture);

    public static EventSource Create(IReadOnlyDictionary<string, string> o)
    {
        var kind = o.TryGetValue("recognizer", out var k) ? k : "fake";
        switch (kind)
        {
            case "fake":
                var fake = new FakeRecognizerOptions
                {
                    Latency = Double(o, "latency", 0.3),
                    SubstitutionRate = Double(o, "sub", 0),
                    DeletionRate = Double(o, "del", 0),
                    InsertionRate = Double(o, "ins", 0),
                    Seed = (int)Double(o, "seed", 1),
                    EmitPartials = !o.ContainsKey("no-partials"),
                };
                var recognizer = new FakeRecognizer(fake);
                return new EventSource($"fake ({fake})", needsAudio: false, (_, f) => recognizer.Generate(f));

            case "sherpa":
                var options = new SherpaModelOptions
                {
                    ModelDirectory = o.TryGetValue("model", out var m) ? m : throw new ArgumentException("--model DIR is required for --recognizer sherpa"),
                    PreferInt8 = !o.ContainsKey("fp32"),
                    NumThreads = (int)Double(o, "threads", 2),
                };
                return new EventSource("sherpa-onnx", needsAudio: true, (self, f) =>
                {
                    var engine = new SherpaRecognizer(options);
                    self.Description = $"sherpa-onnx {engine.ModelName}, {options.NumThreads} threads";
                    var audio = WavFile.ReadMono16k(Path.Combine(f.Folder, f.Audio!));
                    var result = AudioReplay.RunAsync(engine, audio).GetAwaiter().GetResult();
                    engine.DisposeAsync().AsTask().GetAwaiter().GetResult();
                    self._audioSeconds += result.AudioSeconds;
                    self._processingSeconds += result.ProcessingSeconds;
                    return result.Events;
                });

            default:
                throw new ArgumentException($"Unknown recogniser '{kind}' (use fake or sherpa)");
        }
    }

    private static double Double(IReadOnlyDictionary<string, string> o, string key, double fallback) =>
        o.TryGetValue(key, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : fallback;
}
