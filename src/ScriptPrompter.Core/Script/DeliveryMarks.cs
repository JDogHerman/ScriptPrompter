using System.Text.RegularExpressions;

namespace ScriptPrompter.Core.Script;

/// <summary>How a piece of a line is drawn.</summary>
public enum SegmentKind
{
    /// <summary>Ordinary script text.</summary>
    Plain,
    /// <summary>Words to stress: <c>*word*</c> or <c>**words**</c>. Still tracked; drawn bold and underlined.</summary>
    Emphasis,
    /// <summary>A delivery cue such as <c>[pause]</c> or <c>//</c>: drawn as a small marker, never tracked.</summary>
    Cue,
    /// <summary>Other bracketed text inside a line: shown in the direction colour, not tracked.</summary>
    Direction,
    /// <summary>Markup characters (the asterisks of emphasis) that are not drawn.</summary>
    Hidden,
}

/// <summary>A run of a line's characters and how to draw it.</summary>
/// <param name="Start">Offset in the line's text (the same offsets <see cref="ScriptToken.CharStart"/> uses).</param>
/// <param name="Length">Number of characters.</param>
/// <param name="Kind">How to draw it.</param>
/// <param name="Label">For a cue, what to show instead of the source text (for example "⏸ PAUSE").</param>
public sealed record LineSegment(int Start, int Length, SegmentKind Kind, string? Label = null)
{
    public int End => Start + Length;
}

/// <summary>
/// Delivery marks: notation in the script that shows up as cues while reading.
/// <list type="bullet">
/// <item><c>[pause]</c>, <c>[breathe]</c>, <c>[slow]</c>, <c>[faster]</c>, <c>[smile]</c>, <c>[look up]</c> and
/// similar known words in direction marks (brackets or parentheses by default) become cue markers.</item>
/// <item><c>//</c> (or a lone <c>/</c> between words) is a pause mark.</item>
/// <item><c>*word*</c>, <c>**several words**</c> mark emphasis; the asterisks are hidden.</item>
/// </list>
/// Splitting a line into segments never changes its text or its tracked tokens: the parser already
/// skips directions and punctuation, so the evaluation gate is unaffected.
/// </summary>
public static partial class DeliveryMarks
{
    /// <summary>Known cue words (lower case, inside brackets) and how each is shown.</summary>
    private static readonly Dictionary<string, string> Cues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pause"] = "⏸ PAUSE",
        ["long pause"] = "⏸⏸ LONG PAUSE",
        ["beat"] = "⏸ BEAT",
        ["stop"] = "⏸ STOP",
        ["breathe"] = "◦ BREATHE",
        ["breath"] = "◦ BREATHE",
        ["slow"] = "▼ SLOW",
        ["slower"] = "▼ SLOWER",
        ["slow down"] = "▼ SLOW DOWN",
        ["faster"] = "▲ FASTER",
        ["speed up"] = "▲ SPEED UP",
        ["pick up"] = "▲ PICK UP",
        ["smile"] = "☺ SMILE",
        ["look up"] = "↑ LOOK UP",
        ["look at camera"] = "↑ LOOK AT CAMERA",
        ["to camera"] = "↑ TO CAMERA",
        ["louder"] = "◢ LOUDER",
        ["softer"] = "◣ SOFTER",
        ["quietly"] = "◣ QUIETLY",
        ["emphasis"] = "! EMPHASIS",
        ["stress"] = "! STRESS",
        ["applause"] = "⏸ APPLAUSE",
        ["laugh"] = "⏸ LAUGH",
        ["wait"] = "⏸ WAIT",
    };

    /// <summary>True when the bracketed text is a known delivery cue.</summary>
    public static bool IsCue(string inner) => Cues.ContainsKey(inner.Trim());

    /// <summary>The marker shown for a cue word, or null when it is not a known cue.</summary>
    public static string? CueLabel(string inner) => Cues.TryGetValue(inner.Trim(), out var label) ? label : null;

    /// <summary>
    /// A line wholly made of one bracketed cue ("[pause]") is shown as a cue marker; other whole-line
    /// directions keep the direction style. Returns null when the line is not a cue.
    /// </summary>
    public static string? WholeLineCue(string text, DirectionMarkers markers = DirectionMarkers.Default)
    {
        var t = text.Trim();
        if (t is "//" or "/") return Cues["pause"];
        if (t.Length > 2 && DirectionMarkerChars.IsWrapped(t, markers)) return CueLabel(t[1..^1]);
        return null;
    }

    /// <summary>Splits a spoken line into drawable segments that together cover every character.</summary>
    /// <param name="text">The line.</param>
    /// <param name="directions">The line's directions as the parser found them (<see cref="ScriptLine.Directions"/>),
    /// which include pieces of directions spanning several lines; null finds them in this line alone with the default marks.</param>
    public static IReadOnlyList<LineSegment> Segment(string text, IReadOnlyList<DirectionSpan>? directions = null)
    {
        var kinds = new SegmentKind[text.Length];
        var labels = new string?[text.Length];
        directions ??= ScriptParser.DirectionsInLine(text);

        // Directions: a known cue such as "[pause]", or text in the direction style.
        foreach (var d in directions)
        {
            if (d.End > text.Length) continue;
            string? label = d.Complete && d.Length > 2 ? CueLabel(text.Substring(d.Start + 1, d.Length - 2)) : null;
            for (int i = d.Start; i < d.End; i++) kinds[i] = label is null ? SegmentKind.Direction : SegmentKind.Cue;
            if (label is not null) labels[d.Start] = label;
        }

        // Pause slashes.
        foreach (Match m in PauseSlash().Matches(text))
        {
            if (kinds[m.Index] != SegmentKind.Plain) continue;
            for (int i = m.Index; i < m.Index + m.Length; i++) kinds[i] = SegmentKind.Cue;
            labels[m.Index] = Cues["pause"];
        }

        // Emphasis, double before single so "**a b**" is not read as two single-star spans.
        foreach (var (regex, marker) in new[] { (DoubleStar(), 2), (SingleStar(), 1) })
        {
            foreach (Match m in regex.Matches(text))
            {
                if (Enumerable.Range(m.Index, m.Length).Any(i => kinds[i] != SegmentKind.Plain)) continue;
                for (int i = m.Index; i < m.Index + m.Length; i++) kinds[i] = SegmentKind.Emphasis;
                for (int i = 0; i < marker; i++)
                {
                    kinds[m.Index + i] = SegmentKind.Hidden;
                    kinds[m.Index + m.Length - 1 - i] = SegmentKind.Hidden;
                }
            }
        }

        var segments = new List<LineSegment>();
        int start = 0;
        for (int i = 1; i <= text.Length; i++)
        {
            // A cue starts a new segment even right after another cue, so each gets its own marker.
            if (i < text.Length && kinds[i] == kinds[start] && labels[i] is null) continue;
            segments.Add(new LineSegment(start, i - start, kinds[start], labels[start]));
            start = i;
        }
        return segments;
    }

    /// <summary>Whether a line has any marks worth drawing specially (a fast path for plain lines).</summary>
    public static bool HasMarks(string text) =>
        text.Contains('*') || text.Contains('[') || text.Contains('(') || text.Contains('/');

    // "//" anywhere, or a lone "/" with spaces (or line ends) on both sides.
    [GeneratedRegex(@"//+|(?<=^|\s)/(?=\s|$)")]
    private static partial Regex PauseSlash();

    [GeneratedRegex(@"\*\*(?=\S)[^*]+?(?<=\S)\*\*")]
    private static partial Regex DoubleStar();

    [GeneratedRegex(@"(?<!\*)\*(?=[^\s*])[^*]+?(?<=[^\s*])\*(?!\*)")]
    private static partial Regex SingleStar();
}
