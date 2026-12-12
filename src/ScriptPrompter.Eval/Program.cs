using System.Globalization;
using System.Text;
using ScriptPrompter.Core.Evaluation;
using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Eval;
using ScriptPrompter.Speech;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var command = args.Length > 0 ? args[0] : "help";
var options = ParseOptions(args.Skip(1).ToArray());

try
{
    return command switch
    {
        "run" => Run(options),
        "synth" => Synth(options),
        "trace" => Trace(options),
        "tts-synth" => TtsSynth(options),
        "degrade" => Degrade(options),
        _ => Help(),
    };
}
catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or FormatException)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    return 2;
}

static int Help()
{
    Console.WriteLine("""
        ScriptPrompter evaluation harness

        Usage:
          scriptprompter-eval run   [--fixtures DIR] [--out DIR] [--thresholds FILE] [--no-gate] RECOGNISER
          scriptprompter-eval trace --fixture DIR RECOGNISER
          scriptprompter-eval synth [--scripts DIR] [--out DIR]
          scriptprompter-eval tts-synth --voice DIR [--voice2 DIR[@N]] [--scripts DIR] [--out DIR] [--only NAME]
          scriptprompter-eval degrade   [--in DIR] [--out DIR] [--conditions pink:10,babble:10,babble:5+reverb:0.6]

        RECOGNISER is one of:
          --recognizer fake   (default) [--latency S] [--sub RATE] [--del RATE] [--ins RATE] [--seed N] [--no-partials]
          --recognizer sherpa --model DIR [--fp32] [--threads N]   (audio fixtures only)

        run        Replays every fixture through the recogniser and the aligner, prints a
                   scorecard, writes scorecard.csv and scorecard.md, and exits 1 if any fixture
                   misses a threshold (unless --no-gate).
        trace      Prints the pointer after every recogniser event for one fixture.
        synth      Regenerates the synthetic fixtures (timings only) from eval/scripts.
        tts-synth  Renders the same synthetic set as audio with an offline text-to-speech voice.
        degrade    Copies audio fixtures with background noise (pink, crowd babble) and reverb added.
        """);
    return 0;
}

static int Run(Dictionary<string, string> o)
{
    string fixturesDir = o.GetValueOrDefault("fixtures", "fixtures");
    string outDir = o.GetValueOrDefault("out", "results");
    var thresholds = o.TryGetValue("thresholds", out var tf) ? Thresholds.Load(tf)
        : File.Exists("eval/thresholds.json") ? Thresholds.Load("eval/thresholds.json") : new Thresholds();

    var source = EventSource.Create(o);
    var fixtures = Fixture.LoadAll(fixturesDir).Where(f => !source.NeedsAudio || f.Audio is not null).ToList();
    if (fixtures.Count == 0)
    {
        Console.Error.WriteLine($"No {(source.NeedsAudio ? "audio " : "")}fixtures found under {fixturesDir}");
        return 2;
    }

    var rows = new List<(FixtureScore Score, IReadOnlyList<string> Failures)>();
    foreach (var f in fixtures)
    {
        var events = source.Generate(f);
        var score = Evaluator.Run(f, events) with { Wer = Evaluator.WordErrorRate(f, events) };
        rows.Add((score, thresholds.Check(score)));
    }

    Console.WriteLine($"Recogniser: {source.Description}");
    Console.WriteLine(Scorecard.ToText(rows));
    if (source.RealTimeFactor is double rtf) Console.WriteLine($"Real-time factor: {rtf:0.000} (processing seconds per second of audio, {Environment.ProcessorCount} cores)");
    Directory.CreateDirectory(outDir);
    File.WriteAllText(Path.Combine(outDir, "scorecard.csv"), Scorecard.ToCsv(rows), Encoding.UTF8);
    File.WriteAllText(Path.Combine(outDir, "scorecard.md"), Scorecard.ToMarkdown(rows, source.Description, source.RealTimeFactor), Encoding.UTF8);

    int failed = rows.Count(r => r.Failures.Count > 0 && !thresholds.IsKnownIssue(r.Score.Fixture));
    int known = rows.Count(r => r.Failures.Count > 0 && thresholds.IsKnownIssue(r.Score.Fixture));
    string knownNote = known > 0 ? $" ({known} known issue(s) listed in thresholds.json not counted)" : "";
    Console.WriteLine(failed == 0 ? $"PASS: {rows.Count} fixtures{knownNote}" : $"FAIL: {failed} of {rows.Count} fixtures missed a threshold{knownNote}");
    return failed > 0 && !o.ContainsKey("no-gate") ? 1 : 0;
}

static int Trace(Dictionary<string, string> o)
{
    var fixture = Fixture.Load(o.TryGetValue("fixture", out var f) ? f : throw new ArgumentException("--fixture DIR is required"));
    var source = EventSource.Create(o);
    var aligner = new ScriptPrompter.Core.Alignment.StreamingAligner(fixture.Document);
    var tokens = fixture.Document.Tokens;
    foreach (var e in source.Generate(fixture))
    {
        var u = aligner.Process(e);
        int truth = fixture.TruthAt(e.Time);
        string Word(int i) => i < 0 ? "(start)" : $"{i}:{tokens[i].Text}";
        Console.WriteLine($"{e.Time,7:0.00} {(e.IsFinal ? "F" : "p")} heard=\"{string.Join(' ', e.Words.TakeLast(4).Select(w => w.Text))}\" pointer={Word(u.Position)} truth={Word(truth)} {u.State}");
    }
    return 0;
}

static int TtsSynth(Dictionary<string, string> o)
{
    string voice = o.TryGetValue("voice", out var v) ? v : throw new ArgumentException("--voice DIR is required (a sherpa-onnx VITS voice folder)");
    string scriptsDir = o.GetValueOrDefault("scripts", "eval/scripts");
    string outDir = o.GetValueOrDefault("out", "fixtures-generated/tts");
    // A second voice reads alternate speakers' parts in scripts with speaker labels (two hosts on one mic).
    using var renderer = o.TryGetValue("voice2", out var v2) ? new TtsFixtureRenderer(voice, v2) : new TtsFixtureRenderer(voice);
    int count = 0;
    var only = o.GetValueOrDefault("only");
    foreach (var c in SyntheticSet.Build(scriptsDir).Where(c => only is null || c.Fixture.Name == only))
    {
        var (segments, voices) = SyntheticSet.SplitBySpeaker(c);
        var (audio, words) = renderer.Render(segments, speed: (float)(c.WordsPerMinute / 150.0), voices);
        var name = "tts-" + c.Fixture.Name;
        var fixture = new Fixture
        {
            Name = name,
            Description = c.Fixture.Description.Replace("Synthetic: generated timings, no audio.", "")
                + $" Text-to-speech audio ({renderer.VoiceName}); word times inside a line are approximate.",
            Tags = ["tts", .. c.Fixture.Tags.Where(t => t != "synthetic")],
            Audio = "audio.wav",
            Words = words,
        };
        var folder = Path.Combine(outDir, name);
        fixture.Save(folder, c.ScriptText);
        WavFile.WriteMono16(Path.Combine(folder, "audio.wav"), audio, WavFile.SpeechSampleRate);
        Console.WriteLine($"{name}: {audio.Length / (double)WavFile.SpeechSampleRate:0.0} s");
        count++;
    }
    Console.WriteLine($"Wrote {count} text-to-speech fixtures to {outDir}");
    return 0;
}

static int Degrade(Dictionary<string, string> o)
{
    string inDir = o.GetValueOrDefault("in", "fixtures-generated/tts");
    string outDir = o.GetValueOrDefault("out", "fixtures-generated/tts-noisy");
    var conditions = o.GetValueOrDefault("conditions", "pink:10,babble:10,babble:5+reverb:0.6")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var fixtures = Fixture.LoadAll(inDir).Where(f => f.Audio is not null).ToList();
    if (fixtures.Count < 2) throw new ArgumentException($"Need at least two audio fixtures under {inDir} (babble is made from the others)");
    var audio = fixtures.ToDictionary(f => f.Name, f => WavFile.ReadMono16k(Path.Combine(f.Folder, f.Audio!)));
    int seed = 1;

    foreach (var f in fixtures)
    {
        // Babble comes from fixtures of other scripts, so it holds real words that are not this script's.
        var others = fixtures.Where(x => x.Script != f.Script || File.ReadAllText(Path.Combine(x.Folder, x.Script)) != File.ReadAllText(Path.Combine(f.Folder, f.Script)))
            .SelectMany(x => audio[x.Name]).ToArray();

        foreach (var condition in conditions)
        {
            var clean = audio[f.Name];
            float[] result = clean;
            var tags = new List<string>();
            foreach (var part in condition.Split('+'))
            {
                var kv = part.Split(':');
                double value = double.Parse(kv.ElementAtOrDefault(1) ?? "10", CultureInfo.InvariantCulture);
                switch (kv[0])
                {
                    case "pink":
                        result = AudioDegrader.MixAtSnr(result, AudioDegrader.PinkNoise(result.Length, seed++), value);
                        tags.Add($"pink{value:0}");
                        break;
                    case "babble":
                        result = AudioDegrader.MixAtSnr(result, AudioDegrader.Babble(others, result.Length, voices: 4, seed++), value);
                        tags.Add($"babble{value:0}");
                        break;
                    case "reverb":
                        result = AudioDegrader.Reverb(result, value, wet: 0.35, seed++);
                        tags.Add($"reverb{value * 10:0}");
                        break;
                    default:
                        throw new ArgumentException($"Unknown condition '{kv[0]}' (use pink:SNR, babble:SNR, reverb:RT60)");
                }
            }

            var suffix = string.Join('-', tags);
            var name = $"{f.Name}-{suffix}";
            var copy = new Fixture
            {
                Name = name,
                Description = $"{f.Description} Degraded: {condition.Replace("+", ", ")} (SNR in dB, RT60 in seconds).",
                Tags = [.. f.Tags, "noisy", .. tags],
                Audio = "audio.wav",
                Words = f.Words,
            };
            var folder = Path.Combine(outDir, name);
            copy.Save(folder, File.ReadAllText(Path.Combine(f.Folder, f.Script)));
            WavFile.WriteMono16(Path.Combine(folder, "audio.wav"), result, WavFile.SpeechSampleRate);
        }
        Console.WriteLine($"{f.Name}: {conditions.Length} degraded copies");
    }
    return 0;
}

static int Synth(Dictionary<string, string> o)
{
    string scriptsDir = o.GetValueOrDefault("scripts", "eval/scripts");
    string outDir = o.GetValueOrDefault("out", "fixtures/synthetic");
    int count = 0;
    foreach (var c in SyntheticSet.Build(scriptsDir))
    {
        c.Fixture.Save(Path.Combine(outDir, c.Fixture.Name), c.ScriptText);
        count++;
    }
    Console.WriteLine($"Wrote {count} synthetic fixtures to {outDir}");
    return 0;
}

static Dictionary<string, string> ParseOptions(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Unexpected argument '{args[i]}'");
        var key = args[i][2..];
        bool hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
        result[key] = hasValue ? args[++i] : "true";
    }
    return result;
}
