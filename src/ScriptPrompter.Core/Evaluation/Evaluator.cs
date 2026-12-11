using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Evaluation;

/// <summary>Tracking quality for one fixture run. Times in seconds, distances in spoken lines (directions and blank lines skipped).</summary>
public sealed record FixtureScore
{
    public required string Fixture { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>Median time from a word ending to the pointer reaching it, for words read in sequence.</summary>
    public double MedianLag { get; init; }

    /// <summary>95th percentile of the same.</summary>
    public double P95Lag { get; init; }

    /// <summary>Scripted words the pointer never reached within 10 s.</summary>
    public int MissedWords { get; init; }

    /// <summary>Share of 100 ms samples where the pointer is within one line of the truth.</summary>
    public double WithinOneLine { get; init; }

    /// <summary>Worst time to start scrolling again after a pause or ad-lib, back at the same spot.</summary>
    public double? WorstResume { get; init; }

    /// <summary>Worst time to re-lock after a skip or jump back.</summary>
    public double? WorstJumpRecovery { get; init; }

    /// <summary>Most lines the pointer ran ahead of the truth while the speaker was off script or silent.</summary>
    public int MaxDriftLines { get; init; }

    /// <summary>Times the pointer stayed more than one line wrong for over 5 s.</summary>
    public int LostEvents { get; init; }

    /// <summary>Word error rate of the recogniser's final transcript against what was said (not gated).</summary>
    public double? Wer { get; init; }

    /// <summary>Recogniser events processed.</summary>
    public int Events { get; init; }
}

/// <summary>
/// Replays recogniser events for a fixture through the aligner and measures the pointer
/// against the labelled truth. Runs much faster than real time.
/// </summary>
public static class Evaluator
{
    private const double SampleStep = 0.1;
    private const double MissAfter = 10.0;
    private const double PauseGap = 1.5;
    private const double LostAfter = 5.0;
    private const double JumpGrace = 3.0;

    /// <summary>
    /// True when two positions look the same to the reader: the same word of two display lines with
    /// identical words (a repeated chorus line). Tracking either copy shows the speaker the same text.
    /// </summary>
    public static bool IsEcho(ScriptDocument doc, int a, int b)
    {
        if (a == b) return true;
        if (a < 0 || b < 0 || a >= doc.Tokens.Count || b >= doc.Tokens.Count) return false;
        int la = doc.Tokens[a].LineIndex, lb = doc.Tokens[b].LineIndex;
        if (la == lb) return false;
        var wordsA = doc.Tokens.Where(t => t.LineIndex == la).ToList();
        var wordsB = doc.Tokens.Where(t => t.LineIndex == lb).ToList();
        return wordsA.Count == wordsB.Count
            && wordsA.Select(t => t.Text).SequenceEqual(wordsB.Select(t => t.Text))
            && a - wordsA[0].Index == b - wordsB[0].Index;
    }

    public static FixtureScore Run(Fixture fixture, IReadOnlyList<RecognitionEvent> events, AlignerOptions? options = null)
    {
        // Pointer timeline: (time, position) after each event.
        var aligner = new StreamingAligner(fixture.Document, options);
        var timeline = new List<(double Time, int Position)> { (0, -1) };
        foreach (var e in events)
        {
            var update = aligner.Process(e);
            if (update.Position != timeline[^1].Position) timeline.Add((e.Time, update.Position));
        }

        var doc = fixture.Document;
        var words = fixture.Words;
        double endTime = (words.Count > 0 ? words[^1].End : 0) + 3.0;

        int PositionAt(double t)
        {
            int pos = -1;
            foreach (var (time, p) in timeline)
            {
                if (time > t) break;
                pos = p;
            }
            return pos;
        }

        // First time at or after 'from' that the pointer is on token i (or a few words past it).
        double? ReachTime(int i, double from)
        {
            int current = PositionAt(from);
            bool OnIt(int p) => (p >= i && p <= i + 5) || (p > i + 5 && Enumerable.Range(i, 6).Any(k => IsEcho(doc, p, k)));
            if (OnIt(current)) return from;
            foreach (var (time, p) in timeline)
            {
                if (time < from) continue;
                if (time > from + MissAfter) break;
                if (OnIt(p)) return time;
            }
            return null;
        }

        var lags = new List<double>();
        var resumes = new List<double>();
        var jumps = new List<double>();
        int missed = 0;
        int prevIndex = -1;
        double prevEnd = 0;
        bool prevWasAdLib = false;

        foreach (var w in words)
        {
            if (w.ScriptIndex is not int i)
            {
                prevWasAdLib = true;
                prevEnd = w.End;
                continue;
            }

            bool isJump = prevIndex >= 0 && i != prevIndex + 1;
            bool isResume = !isJump && prevIndex >= 0 && (prevWasAdLib || w.Start - prevEnd > PauseGap);
            var reach = ReachTime(i, w.Start);

            if (reach is null)
            {
                missed++;
            }
            else if (isJump)
            {
                jumps.Add(reach.Value - w.Start);
            }
            else if (isResume)
            {
                resumes.Add(reach.Value - w.Start);
            }
            else
            {
                lags.Add(Math.Max(0, reach.Value - w.End));
            }

            prevIndex = i;
            prevEnd = w.End;
            prevWasAdLib = false;
        }

        // Sampled position error and lost events.
        double firstStart = words.Count > 0 ? words[0].Start : 0;
        int samples = 0, within = 0, lost = 0;
        var jumpStarts = new List<double>();
        for (int k = 1; k < words.Count; k++)
        {
            var prevScripted = words.Take(k).LastOrDefault(w => w.ScriptIndex is not null);
            if (words[k].ScriptIndex is int idx && prevScripted?.ScriptIndex is int prevIdx && idx != prevIdx + 1) jumpStarts.Add(words[k].Start);
        }
        double wrongSince = -1;
        bool lostCounted = false;
        for (double t = firstStart; t <= endTime; t += SampleStep)
        {
            // Recovery after a skip or jump is scored by the jump metric, not here.
            if (jumpStarts.Any(j => t >= j && t < j + JumpGrace)) continue;
            int pointerNow = PositionAt(t), truthNow = fixture.TruthAt(t);
            int lineError = IsEcho(doc, pointerNow, truthNow) ? 0 : doc.SpokenLineOf(pointerNow) - doc.SpokenLineOf(truthNow);
            samples++;
            if (Math.Abs(lineError) <= 1) within++;

            if (Math.Abs(lineError) > 1)
            {
                if (wrongSince < 0) wrongSince = t;
                if (!lostCounted && t - wrongSince > LostAfter)
                {
                    lost++;
                    lostCounted = true;
                }
            }
            else
            {
                wrongSince = -1;
                lostCounted = false;
            }
        }

        // Drift: how far the pointer runs ahead while the speaker is ad-libbing or silent.
        // Catching up to the last scripted word (recogniser latency) is not drift.
        int maxDrift = 0;
        foreach (var (spanStart, spanEnd) in OffScriptSpans(words))
        {
            int baseline = Math.Max(fixture.TruthAt(spanStart), PositionAt(spanStart));
            for (double t = spanStart; t < spanEnd; t += SampleStep)
            {
                int ahead = doc.SpokenLineOf(PositionAt(t)) - doc.SpokenLineOf(baseline);
                if (PositionAt(t) > baseline && ahead > maxDrift) maxDrift = ahead;
            }
        }

        return new FixtureScore
        {
            Fixture = fixture.Name,
            Tags = fixture.Tags,
            MedianLag = Percentile(lags, 0.5),
            P95Lag = Percentile(lags, 0.95),
            MissedWords = missed,
            WithinOneLine = samples == 0 ? 1 : (double)within / samples,
            WorstResume = resumes.Count == 0 ? null : resumes.Max(),
            WorstJumpRecovery = jumps.Count == 0 ? null : jumps.Max(),
            MaxDriftLines = maxDrift,
            LostEvents = lost,
            Events = events.Count,
        };
    }

    /// <summary>
    /// Time spans with no scripted speech: runs of ad-lib words (until the next scripted word starts)
    /// and silences longer than one second.
    /// </summary>
    private static IEnumerable<(double Start, double End)> OffScriptSpans(IReadOnlyList<SpokenWord> words)
    {
        double? adLibStart = null;
        for (int k = 0; k < words.Count; k++)
        {
            var w = words[k];
            if (w.ScriptIndex is null)
            {
                adLibStart ??= w.Start;
                continue;
            }
            if (adLibStart is double s)
            {
                yield return (s, w.Start);
                adLibStart = null;
            }
            else if (k > 0 && w.Start - words[k - 1].End > 1.0)
            {
                yield return (words[k - 1].End, w.Start);
            }
        }
        if (adLibStart is double tail) yield return (tail, words[^1].End + 3.0);
    }

    /// <summary>Word error rate of the final results against the fixture's spoken words.</summary>
    public static double WordErrorRate(Fixture fixture, IReadOnlyList<RecognitionEvent> events)
    {
        var reference = fixture.Words.SelectMany(w => ScriptPrompter.Core.Script.TextNormalizer.Tokenize(w.Text)).ToArray();
        var hypothesis = events.Where(e => e.IsFinal).SelectMany(e => e.Words).Select(w => w.Text).ToArray();
        if (reference.Length == 0) return hypothesis.Length == 0 ? 0 : 1;

        var prev = new int[hypothesis.Length + 1];
        var cur = new int[hypothesis.Length + 1];
        for (int j = 0; j <= hypothesis.Length; j++) prev[j] = j;
        for (int i = 1; i <= reference.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= hypothesis.Length; j++)
            {
                int cost = reference[i - 1] == hypothesis[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return (double)prev[hypothesis.Length] / reference.Length;
    }

    public static double Percentile(IReadOnlyList<double> values, double p)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToArray();
        double rank = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }
}
