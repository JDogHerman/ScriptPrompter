using System.Globalization;
using System.Text;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tracking;

/// <summary>One entry of a report as shown in the window; <see cref="LineIndex"/> lets a click jump there.</summary>
public sealed record ReportItem(string Text, int? LineIndex = null);

/// <summary>Turns a <see cref="RehearsalReport"/> into plain words for the report window and for saving.</summary>
public static class RehearsalReportText
{
    /// <summary>"1:05", "12:30", "1:02:03".</summary>
    public static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return t.TotalHours >= 1
            ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Headline numbers: time, pace, how much was read.</summary>
    public static IReadOnlyList<string> Summary(RehearsalReport report)
    {
        var lines = new List<string>
        {
            $"Total time {Duration(report.TotalSeconds)} (reading {Duration(report.ReadingSeconds)})",
            report.WordsPerMinute > 0 ? $"Average pace {report.WordsPerMinute:0} words per minute" : "Pace not measured yet",
            $"Read {report.WordsRead} of {report.WordsInScript} words{(report.ReachedEnd ? ", reached the end" : "")}",
        };
        return lines;
    }

    /// <summary>The detailed findings, each tied to a line where it has one.</summary>
    public static IReadOnlyList<ReportItem> Items(RehearsalReport report, ScriptDocument script)
    {
        var items = new List<ReportItem>();
        foreach (var line in report.SkippedLines)
        {
            items.Add(new ReportItem($"Skipped: {Preview(script, line)}", line));
        }
        foreach (var stretch in report.OffScript)
        {
            string what = stretch.Lost ? "Lost the place" : "Ad-lib";
            items.Add(new ReportItem($"{what} for {Duration(stretch.Duration)} at {Duration(stretch.Start)}, near: {Preview(script, stretch.LineIndex)}", stretch.LineIndex));
        }
        foreach (var section in report.PaceSections)
        {
            string what = section.Slower ? "Slower" : "Faster";
            string range = section.FirstLine == section.LastLine
                ? Preview(script, section.FirstLine)
                : $"{Preview(script, section.FirstLine)} … {Preview(script, section.LastLine)}";
            items.Add(new ReportItem($"{what} ({section.WordsPerMinute:0} wpm): {range}", section.FirstLine));
        }
        return items.OrderBy(i => i.LineIndex ?? int.MaxValue).ToList();
    }

    /// <summary>The whole report as text, for saving next to the script.</summary>
    public static string ToText(RehearsalReport report, ScriptDocument script, string scriptName, DateTime when)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Rehearsal report: {scriptName}");
        sb.AppendLine(when.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        sb.AppendLine();
        foreach (var line in Summary(report)) sb.AppendLine(line);
        sb.AppendLine();
        var items = Items(report, script);
        if (items.Count == 0) sb.AppendLine("No skipped lines, ad-libs or pace changes to report.");
        foreach (var item in items)
        {
            string where = item.LineIndex is int li ? $"Line {SpokenLineNumber(script, li)}: " : "";
            sb.AppendLine($"- {where}{item.Text}");
        }
        return sb.ToString();
    }

    /// <summary>The 1-based number of a line counting only lines with words to say, as the status bar shows.</summary>
    public static int SpokenLineNumber(ScriptDocument script, int lineIndex) =>
        script.Lines.Take(Math.Clamp(lineIndex, 0, script.Lines.Count - 1) + 1).Count(l => l.IsSpoken);

    /// <summary>The start of a line, cut at a word boundary.</summary>
    public static string Preview(ScriptDocument script, int lineIndex, int maxChars = 48)
    {
        if (lineIndex < 0 || lineIndex >= script.Lines.Count) return "";
        var text = script.Lines[lineIndex].Text.Trim();
        if (text.Length <= maxChars) return $"\"{text}\"";
        int cut = text.LastIndexOf(' ', maxChars);
        return $"\"{text[..(cut > maxChars / 2 ? cut : maxChars)]}…\"";
    }
}
