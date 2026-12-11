using System.Globalization;
using System.Text;
using ScriptPrompter.Core.Evaluation;
using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Eval;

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
          scriptprompter-eval run   [--fixtures DIR] [--out DIR] [--thresholds FILE] [--no-gate]
                                    [--latency S] [--sub RATE] [--del RATE] [--ins RATE] [--seed N] [--no-partials]
          scriptprompter-eval synth [--scripts DIR] [--out DIR]

        run    Replays every fixture through the fake recogniser and the aligner, prints a
               scorecard, writes scorecard.csv and scorecard.md, and exits 1 if any fixture
               misses a threshold (unless --no-gate).
        synth  Regenerates the synthetic fixtures from the scripts in eval/scripts.
        """);
    return 0;
}

static int Run(Dictionary<string, string> o)
{
    string fixturesDir = o.GetValueOrDefault("fixtures", "fixtures");
    string outDir = o.GetValueOrDefault("out", "results");
    var thresholds = o.TryGetValue("thresholds", out var tf) ? Thresholds.Load(tf)
        : File.Exists("eval/thresholds.json") ? Thresholds.Load("eval/thresholds.json") : new Thresholds();

    var fakeOptions = new FakeRecognizerOptions
    {
        Latency = double.Parse(o.GetValueOrDefault("latency", "0.3"), CultureInfo.InvariantCulture),
        SubstitutionRate = double.Parse(o.GetValueOrDefault("sub", "0"), CultureInfo.InvariantCulture),
        DeletionRate = double.Parse(o.GetValueOrDefault("del", "0"), CultureInfo.InvariantCulture),
        InsertionRate = double.Parse(o.GetValueOrDefault("ins", "0"), CultureInfo.InvariantCulture),
        Seed = int.Parse(o.GetValueOrDefault("seed", "1"), CultureInfo.InvariantCulture),
        EmitPartials = !o.ContainsKey("no-partials"),
    };

    var fixtures = Fixture.LoadAll(fixturesDir);
    if (fixtures.Count == 0)
    {
        Console.Error.WriteLine($"No fixtures found under {fixturesDir}");
        return 2;
    }

    var recognizer = new FakeRecognizer(fakeOptions);
    var rows = fixtures
        .Select(f => (Score: Evaluator.Run(f, recognizer.Generate(f)), Fixture: f))
        .Select(r => (r.Score, Failures: thresholds.Check(r.Score)))
        .ToList();

    Console.WriteLine($"Recogniser: fake ({fakeOptions})");
    Console.WriteLine(Scorecard.ToText(rows));
    Directory.CreateDirectory(outDir);
    File.WriteAllText(Path.Combine(outDir, "scorecard.csv"), Scorecard.ToCsv(rows), Encoding.UTF8);
    File.WriteAllText(Path.Combine(outDir, "scorecard.md"), Scorecard.ToMarkdown(rows, $"fake ({fakeOptions})"), Encoding.UTF8);

    int failed = rows.Count(r => r.Failures.Count > 0 && !thresholds.IsKnownIssue(r.Score.Fixture));
    int known = rows.Count(r => r.Failures.Count > 0 && thresholds.IsKnownIssue(r.Score.Fixture));
    string knownNote = known > 0 ? $" ({known} known issue(s) listed in thresholds.json not counted)" : "";
    Console.WriteLine(failed == 0 ? $"PASS: {rows.Count} fixtures{knownNote}" : $"FAIL: {failed} of {rows.Count} fixtures missed a threshold{knownNote}");
    return failed > 0 && !o.ContainsKey("no-gate") ? 1 : 0;
}

static int Trace(Dictionary<string, string> o)
{
    var fixture = Fixture.Load(o.TryGetValue("fixture", out var f) ? f : throw new ArgumentException("--fixture DIR is required"));
    var recognizer = new FakeRecognizer(new FakeRecognizerOptions
    {
        Latency = double.Parse(o.GetValueOrDefault("latency", "0.3"), CultureInfo.InvariantCulture),
        SubstitutionRate = double.Parse(o.GetValueOrDefault("sub", "0"), CultureInfo.InvariantCulture),
        DeletionRate = double.Parse(o.GetValueOrDefault("del", "0"), CultureInfo.InvariantCulture),
        InsertionRate = double.Parse(o.GetValueOrDefault("ins", "0"), CultureInfo.InvariantCulture),
        Seed = int.Parse(o.GetValueOrDefault("seed", "1"), CultureInfo.InvariantCulture),
    });
    var aligner = new ScriptPrompter.Core.Alignment.StreamingAligner(fixture.Document);
    var tokens = fixture.Document.Tokens;
    foreach (var e in recognizer.Generate(fixture))
    {
        var u = aligner.Process(e);
        int truth = fixture.TruthAt(e.Time);
        string Word(int i) => i < 0 ? "(start)" : $"{i}:{tokens[i].Text}";
        Console.WriteLine($"{e.Time,7:0.00} {(e.IsFinal ? "F" : "p")} heard=\"{e.Words[^1].Text}\" pointer={Word(u.Position)} truth={Word(truth)} {u.State}");
    }
    return 0;
}

static int Synth(Dictionary<string, string> o)
{
    string scriptsDir = o.GetValueOrDefault("scripts", "eval/scripts");
    string outDir = o.GetValueOrDefault("out", "fixtures/synthetic");
    int count = 0;
    foreach (var (fixture, scriptText) in SyntheticSet.Build(scriptsDir))
    {
        fixture.Save(Path.Combine(outDir, fixture.Name), scriptText);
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
