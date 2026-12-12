using System.Text.RegularExpressions;

namespace ScriptPrompter.Core.Script;

/// <summary>
/// Parses plain-text scripts. Rules:
/// <list type="bullet">
/// <item>A line wholly inside [brackets] or (parentheses) is a stage direction: shown, not tracked.</item>
/// <item>Bracketed or parenthesised text inside a line is shown but not tracked.</item>
/// <item>A leading speaker label in capitals followed by a colon ("HOST: Good evening", or "HOST:" on a line
/// of its own) is shown but not tracked. See <see cref="ScriptSpeakers"/> for who owns each line.</item>
/// <item>Blank lines are kept for layout.</item>
/// </list>
/// </summary>
public static partial class ScriptParser
{
    public static ScriptDocument Parse(string text)
    {
        var lines = new List<ScriptLine>();
        var tokens = new List<ScriptToken>();
        var rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        for (int li = 0; li < rawLines.Length; li++)
        {
            var line = rawLines[li].TrimEnd();
            var trimmed = line.Trim();
            bool isDirection = trimmed.Length > 1
                && ((trimmed[0] == '[' && trimmed[^1] == ']') || (trimmed[0] == '(' && trimmed[^1] == ')'));

            int lineTokensBefore = tokens.Count;
            if (!isDirection && trimmed.Length > 0)
            {
                var mask = BuildSpokenMask(line);
                foreach (var raw in TextNormalizer.SplitWords(line))
                {
                    if (!mask[raw.Start]) continue;
                    foreach (var word in TextNormalizer.NormalizeWord(raw.Text))
                    {
                        tokens.Add(new ScriptToken(tokens.Count, word, li, raw.Start, raw.Length));
                    }
                }
            }

            lines.Add(new ScriptLine(li, line, tokens.Count > lineTokensBefore));
        }

        return new ScriptDocument(lines, tokens);
    }

    /// <summary>Marks which characters of a line are spoken (true) or display-only (false).</summary>
    private static bool[] BuildSpokenMask(string line)
    {
        var mask = new bool[line.Length];
        Array.Fill(mask, true);

        var label = SpeakerLabel().Match(line);
        if (label.Success)
        {
            for (int i = 0; i < label.Length; i++) mask[i] = false;
        }

        int depth = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] is '[' or '(') depth++;
            if (depth > 0) mask[i] = false;
            if (line[i] is ']' or ')' && depth > 0) depth--;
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
