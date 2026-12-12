using System.Globalization;
using System.Text.RegularExpressions;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Osc;

/// <summary>A cue marker in the script and the message it sends when the speaker reaches it.</summary>
/// <param name="AfterPosition">
/// The last script word before the marker (-1 when nothing comes before it). The cue fires once the
/// speaker has said that word.
/// </param>
/// <param name="LineIndex">Display line the marker is on.</param>
/// <param name="Label">What the marker names, for example "12" or "/lights/go".</param>
/// <param name="Message">The OSC message it sends.</param>
public sealed record OscCue(int AfterPosition, int LineIndex, string Label, OscMessage Message);

/// <summary>
/// Cue markers written in the script, in square brackets, on their own line or inside a line:
/// <list type="bullet">
/// <item><c>[CUE 12]</c> sends <c>/cue/12/go</c>, which starts cue 12 in QLab.</item>
/// <item><c>[OSC /any/address 1 2.5 "text"]</c> sends that address with those arguments
/// (whole numbers as int, decimals as float, everything else as a string).</item>
/// </list>
/// Like all bracketed text, markers are shown but never tracked, so they do not change alignment.
/// </summary>
public static partial class OscCues
{
    public static IReadOnlyList<OscCue> Find(ScriptDocument doc)
    {
        var cues = new List<OscCue>();
        int nextToken = 0; // first token at or after the current marker
        foreach (var line in doc.Lines)
        {
            foreach (Match m in Marker().Matches(line.Text))
            {
                var message = Parse(m.Groups[1].Value, m.Groups[2].Value.Trim(), out string label);
                if (message is null) continue;
                while (nextToken < doc.Tokens.Count && Before(doc.Tokens[nextToken], line.Index, m.Index)) nextToken++;
                cues.Add(new OscCue(nextToken - 1, line.Index, label, message));
            }
        }
        return cues;
    }

    /// <summary>True when a marker's text is a cue this class understands (for drawing it as one).</summary>
    public static bool IsCueMarker(string bracketed) => Marker().Match(bracketed) is { Success: true } m
        && Parse(m.Groups[1].Value, m.Groups[2].Value.Trim(), out _) is not null;

    private static bool Before(ScriptToken token, int lineIndex, int charIndex) =>
        token.LineIndex < lineIndex || (token.LineIndex == lineIndex && token.CharStart < charIndex);

    private static OscMessage? Parse(string kind, string body, out string label)
    {
        label = body;
        if (body.Length == 0) return null;
        if (kind.Equals("CUE", StringComparison.OrdinalIgnoreCase))
        {
            // QLab cue numbers may contain dots or letters ("12", "12.5", "A1"); a slash would change the address.
            if (body.Contains('/') || body.Any(char.IsWhiteSpace)) return null;
            return new OscMessage($"/cue/{body}/go");
        }

        var parts = Arguments().Matches(body).Select(p => p.Value).ToList();
        if (parts.Count == 0 || !parts[0].StartsWith('/')) return null;
        label = parts[0];
        var args = parts.Skip(1).Select(ParseArgument).ToArray();
        return new OscMessage(parts[0], args);
    }

    private static object ParseArgument(string text)
    {
        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"') return text[1..^1];
        if (int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int i)) return i;
        if (text.Contains('.') && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return f;
        return text;
    }

    // [CUE 12] or [OSC /address args...]; case-insensitive keyword.
    [GeneratedRegex(@"\[\s*(CUE|OSC)\s+([^\[\]]*)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();

    // Words, or "quoted strings" kept whole.
    [GeneratedRegex(@"""[^""]*""|\S+")]
    private static partial Regex Arguments();
}
