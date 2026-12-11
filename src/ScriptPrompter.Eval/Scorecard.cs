using System.Text;
using ScriptPrompter.Core.Evaluation;

namespace ScriptPrompter.Eval;

internal static class Scorecard
{
    private static readonly string[] Headers =
        ["Fixture", "Tags", "Median lag s", "p95 lag s", "Within 1 line", "Resume s", "Jump s", "Drift lines", "Lost", "Missed", "WER", "Result"];

    private static string[] Cells((FixtureScore Score, IReadOnlyList<string> Failures) r) =>
    [
        r.Score.Fixture,
        string.Join(' ', r.Score.Tags),
        r.Score.MedianLag.ToString("0.00"),
        r.Score.P95Lag.ToString("0.00"),
        r.Score.WithinOneLine.ToString("P1"),
        r.Score.WorstResume?.ToString("0.00") ?? "-",
        r.Score.WorstJumpRecovery?.ToString("0.00") ?? "-",
        r.Score.MaxDriftLines.ToString(),
        r.Score.LostEvents.ToString(),
        r.Score.MissedWords.ToString(),
        r.Score.Wer?.ToString("P1") ?? "-",
        r.Failures.Count == 0 ? "pass" : "FAIL: " + string.Join("; ", r.Failures),
    ];

    public static string ToText(IReadOnlyList<(FixtureScore Score, IReadOnlyList<string> Failures)> rows)
    {
        var table = rows.Select(Cells).Prepend(Headers).ToList();
        var widths = Enumerable.Range(0, Headers.Length).Select(c => table.Max(r => r[c].Length)).ToArray();
        var sb = new StringBuilder();
        foreach (var row in table)
        {
            sb.AppendLine(string.Join("  ", row.Select((cell, c) => c == row.Length - 1 ? cell : cell.PadRight(widths[c]))).TrimEnd());
        }
        return sb.ToString();
    }

    public static string ToCsv(IReadOnlyList<(FixtureScore Score, IReadOnlyList<string> Failures)> rows)
    {
        static string Quote(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', Headers.Select(Quote)));
        foreach (var r in rows) sb.AppendLine(string.Join(',', Cells(r).Select(Quote)));
        return sb.ToString();
    }

    public static string ToMarkdown(IReadOnlyList<(FixtureScore Score, IReadOnlyList<string> Failures)> rows, string recognizer, double? realTimeFactor = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Tracking scorecard");
        sb.AppendLine();
        sb.AppendLine($"Recogniser: {recognizer}");
        if (realTimeFactor is double rtf) sb.AppendLine($"<br>Real-time factor: {rtf:0.000}");
        sb.AppendLine();
        sb.AppendLine("| " + string.Join(" | ", Headers) + " |");
        sb.AppendLine("|" + string.Concat(Enumerable.Repeat(" --- |", Headers.Length)));
        foreach (var r in rows) sb.AppendLine("| " + string.Join(" | ", Cells(r).Select(c => c.Replace("|", "/"))) + " |");
        return sb.ToString();
    }
}
