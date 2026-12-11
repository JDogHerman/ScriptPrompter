using System.Text.Json;

namespace ScriptPrompter.Core.Evaluation;

/// <summary>Pass/fail targets for the evaluation gate (see eval/thresholds.json).</summary>
public sealed record Thresholds
{
    public double MaxMedianLag { get; init; } = 0.5;
    public double MaxP95Lag { get; init; } = 1.2;
    public double MinWithinOneLine { get; init; } = 0.95;
    public double MaxResume { get; init; } = 1.2;
    public double MaxJumpRecovery { get; init; } = 3.0;
    public int MaxDriftLines { get; init; }
    public int MaxLostEvents { get; init; }
    public int MaxMissedWords { get; init; } = 3;

    /// <summary>Fixtures with a known, tracked problem: still scored and reported, but they do not fail the gate.</summary>
    public IReadOnlyList<string> KnownIssues { get; init; } = [];

    public bool IsKnownIssue(string fixture) => KnownIssues.Contains(fixture, StringComparer.Ordinal);

    public static Thresholds Load(string path) =>
        JsonSerializer.Deserialize<Thresholds>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? new Thresholds();

    /// <summary>Returns the failed checks for a score, empty when it passes.</summary>
    public IReadOnlyList<string> Check(FixtureScore s)
    {
        var failures = new List<string>();
        if (s.MedianLag > MaxMedianLag) failures.Add($"median lag {s.MedianLag:0.00}s > {MaxMedianLag:0.00}s");
        if (s.P95Lag > MaxP95Lag) failures.Add($"p95 lag {s.P95Lag:0.00}s > {MaxP95Lag:0.00}s");
        if (s.WithinOneLine < MinWithinOneLine) failures.Add($"within one line {s.WithinOneLine:P1} < {MinWithinOneLine:P0}");
        if (s.WorstResume > MaxResume) failures.Add($"resume {s.WorstResume:0.00}s > {MaxResume:0.00}s");
        if (s.WorstJumpRecovery > MaxJumpRecovery) failures.Add($"jump recovery {s.WorstJumpRecovery:0.00}s > {MaxJumpRecovery:0.00}s");
        if (s.MaxDriftLines > MaxDriftLines) failures.Add($"drift {s.MaxDriftLines} lines > {MaxDriftLines}");
        if (s.LostEvents > MaxLostEvents) failures.Add($"lost {s.LostEvents} > {MaxLostEvents}");
        if (s.MissedWords > MaxMissedWords) failures.Add($"missed {s.MissedWords} words > {MaxMissedWords}");
        return failures;
    }
}
