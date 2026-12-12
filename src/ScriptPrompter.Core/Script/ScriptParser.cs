using System.Text.RegularExpressions;

namespace ScriptPrompter.Core.Script;

/// <summary>
/// Parses plain-text scripts. Rules:
/// <list type="bullet">
/// <item>Text inside direction marks (by default [brackets] and (parentheses), see <see cref="DirectionMarkers"/>)
/// is a stage direction: shown, not tracked. A line with nothing else to say is a direction line.</item>
/// <item>A direction may run over several lines, but not past a blank line: an opening mark that is not
/// closed by the end of its paragraph is treated as ordinary text, so a stray "(" cannot hide the script.</item>
/// <item>A leading speaker label in capitals followed by a colon ("HOST: Good evening", or "HOST:" on a line
/// of its own) is shown but not tracked. See <see cref="ScriptSpeakers"/> for who owns each line.</item>
/// <item>Blank lines are kept for layout.</item>
/// </list>
/// </summary>
public static partial class ScriptParser
{
    public static ScriptDocument Parse(string text) => Parse(text, DirectionMarkers.Default);

    public static ScriptDocument Parse(string text, DirectionMarkers markers)
    {
        var rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < rawLines.Length; i++) rawLines[i] = rawLines[i].TrimEnd();

        var directions = FindDirections(rawLines, markers);
        var lines = new List<ScriptLine>();
        var tokens = new List<ScriptToken>();

        for (int li = 0; li < rawLines.Length; li++)
        {
            var line = rawLines[li];
            int lineTokensBefore = tokens.Count;
            if (line.Trim().Length > 0)
            {
                var mask = BuildSpokenMask(line, directions[li]);
                foreach (var raw in TextNormalizer.SplitWords(line))
                {
                    if (!mask[raw.Start]) continue;
                    foreach (var word in TextNormalizer.NormalizeWord(raw.Text))
                    {
                        tokens.Add(new ScriptToken(tokens.Count, word, li, raw.Start, raw.Length));
                    }
                }
            }

            lines.Add(new ScriptLine(li, line, tokens.Count > lineTokensBefore) { Directions = directions[li] });
        }

        return new ScriptDocument(lines, tokens, markers);
    }

    /// <summary>The directions in a single line on its own (no carry-over from other lines).</summary>
    public static IReadOnlyList<DirectionSpan> DirectionsInLine(string line, DirectionMarkers markers = DirectionMarkers.Default) =>
        FindDirections([line], markers)[0];

    /// <summary>
    /// Matches opening and closing marks within each paragraph and returns, per line, the outermost
    /// directions clipped to that line. Unmatched marks are ordinary text.
    /// </summary>
    private static List<DirectionSpan>[] FindDirections(string[] lines, DirectionMarkers markers)
    {
        var result = new List<DirectionSpan>[lines.Length];
        for (int i = 0; i < lines.Length; i++) result[i] = [];
        if (markers == DirectionMarkers.None) return result;

        // Matched pairs as (line, column) of the opening and closing marks; only outermost pairs are kept.
        var pairs = new List<((int L, int C) Open, (int L, int C) Close)>();
        var stack = new List<(char Closer, int L, int C)>();

        for (int li = 0; li <= lines.Length; li++)
        {
            bool paragraphEnds = li == lines.Length || lines[li].Trim().Length == 0;
            if (paragraphEnds)
            {
                stack.Clear(); // unclosed marks stay ordinary text
                continue;
            }

            var line = lines[li];
            for (int c = 0; c < line.Length; c++)
            {
                char ch = line[c];
                if (DirectionMarkerChars.CloserFor(ch, markers) is { } closer)
                {
                    stack.Add((closer, li, c));
                }
                else if (DirectionMarkerChars.IsCloser(ch, markers))
                {
                    int match = stack.FindLastIndex(s => s.Closer == ch);
                    if (match < 0) continue; // a closing mark with nothing open is ordinary text
                    var open = stack[match];
                    stack.RemoveRange(match, stack.Count - match);
                    // Drop pairs this one encloses; it is outermost until something encloses it.
                    pairs.RemoveAll(p => Before((open.L, open.C), p.Open));
                    pairs.Add(((open.L, open.C), (li, c)));
                }
            }
        }

        foreach (var (open, close) in pairs)
        {
            for (int li = open.L; li <= close.L; li++)
            {
                int start = li == open.L ? open.C : 0;
                int end = li == close.L ? close.C + 1 : lines[li].Length;
                if (end > start) result[li].Add(new DirectionSpan(start, end - start, open.L == close.L));
            }
        }
        foreach (var list in result) list.Sort((a, b) => a.Start.CompareTo(b.Start));
        return result;

        static bool Before((int L, int C) a, (int L, int C) b) => a.L < b.L || (a.L == b.L && a.C < b.C);
    }

    /// <summary>Marks which characters of a line are spoken (true) or display-only (false).</summary>
    private static bool[] BuildSpokenMask(string line, IReadOnlyList<DirectionSpan> directions)
    {
        var mask = new bool[line.Length];
        Array.Fill(mask, true);

        var label = SpeakerLabel().Match(line);
        if (label.Success)
        {
            for (int i = 0; i < label.Length; i++) mask[i] = false;
        }

        foreach (var d in directions)
        {
            for (int i = d.Start; i < d.End; i++) mask[i] = false;
        }
        return mask;
    }

    /// <summary>
    /// The speaker label at the start of a line, if any: where it is (from its first letter to the
    /// colon) and the speaker's name in upper case with single spaces.
    /// </summary>
    public static (int Start, int Length, string Name)? MatchSpeakerLabel(string line)
    {
        var m = SpeakerLabel().Match(line);
        if (!m.Success) return null;
        var name = m.Groups["name"];
        string clean = string.Join(' ', name.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
        return (name.Index, m.Groups["colon"].Index + 1 - name.Index, clean);
    }

    // "HOST:", "MARY JANE:", "DR. SMITH:" at the start of a line, followed by the words or the line end.
    [GeneratedRegex(@"^\s*(?<name>[A-Z][A-Z0-9 .'\-]{0,30}?)\s*(?<colon>:)(\s|$)")]
    private static partial Regex SpeakerLabel();
}
