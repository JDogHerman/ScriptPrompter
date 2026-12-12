using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ScriptPrompter.Core.Evaluation;
using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Speech;

namespace ScriptPrompter.Droid;

/// <summary>
/// The desktop real-audio evaluation, run on the phone: each bundled text-to-speech fixture is
/// pushed through the recogniser as fast as the phone allows, then scored against the gate.
/// </summary>
internal static class Benchmark
{
    public static async Task<string> RunAsync(string bundle, string model, int threads, Action<string> log)
    {
        var thresholds = Thresholds.Load(Path.Combine(bundle, "thresholds.json"));
        var fixtures = Fixture.LoadAll(Path.Combine(bundle, "fixtures")).Where(f => f.Audio is not null).ToList();
        var options = new SherpaModelOptions { ModelDirectory = Path.Combine(bundle, "models", model), NumThreads = threads };
        var report = new StringBuilder();
        void Line(string s) { report.AppendLine(s); log(s); }

        Line($"Benchmark: {model}, {threads} threads, {fixtures.Count} fixtures");
        double audio = 0, busy = 0, loadTotal = 0;
        int passed = 0;
        foreach (var f in fixtures)
        {
            var load = Stopwatch.StartNew();
            var engine = new SherpaRecognizer(options);
            loadTotal += load.Elapsed.TotalSeconds;
            var samples = WavFile.ReadMono16k(Path.Combine(f.Folder, f.Audio!));
            var result = await Task.Run(() => AudioReplay.RunAsync(engine, samples)).ConfigureAwait(false);
            await engine.DisposeAsync().ConfigureAwait(false);
            audio += result.AudioSeconds;
            busy += result.ProcessingSeconds;

            var score = Evaluator.Run(f, result.Events) with { Wer = Evaluator.WordErrorRate(f, result.Events) };
            var failures = thresholds.Check(score);
            bool ok = failures.Count == 0 || thresholds.IsKnownIssue(f.Name);
            if (ok) passed++;
            string detail = failures.Count > 0 ? $" ({string.Join("; ", failures)})" : "";
            Line(string.Create(CultureInfo.InvariantCulture,
                $"{(ok ? "PASS" : "FAIL")} {f.Name}: lag {score.MedianLag:0.00}s, p95 {score.P95Lag:0.00}s, WER {score.Wer:P0}, RTF {result.RealTimeFactor:0.00}{detail}"));
        }
        Line(string.Create(CultureInfo.InvariantCulture,
            $"Result: {passed} of {fixtures.Count} pass, real-time factor {(audio > 0 ? busy / audio : 0):0.00} over {audio:0}s of audio, model load {loadTotal / Math.Max(1, fixtures.Count):0.0}s"));
        return report.ToString();
    }
}
