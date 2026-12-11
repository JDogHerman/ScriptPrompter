using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Display;

/// <summary>How the window marks where the speaker is.</summary>
public enum HighlightStyle
{
    /// <summary>Current word in the accent colour and a band behind the current line.</summary>
    WordAndLine,
    /// <summary>Current word only.</summary>
    Word,
    /// <summary>Band behind the current line only.</summary>
    Line,
    /// <summary>Only said words dimmed.</summary>
    Off,
}

/// <summary>
/// Splits a line of script into what has been said (past), the word just heard (current) and what
/// is still to come (future), as character ranges of the line's display text.
/// </summary>
/// <param name="PastEnd">Characters [0, PastEnd) are said.</param>
/// <param name="CurrentStart">Start of the current word; equals <paramref name="CurrentEnd"/> when this line has none.</param>
/// <param name="CurrentEnd">Characters [CurrentEnd, length) are still to come.</param>
public readonly record struct ReadingSpans(int PastEnd, int CurrentStart, int CurrentEnd)
{
    public bool HasCurrent => CurrentEnd > CurrentStart;

    /// <param name="lineLength">Length of the line's display text.</param>
    /// <param name="lineTokens">The line's tracked tokens, in order.</param>
    /// <param name="position">Index of the last word heard (-1 before the first).</param>
    /// <param name="markCurrent">False to treat the current word as past (no word highlight).</param>
    public static ReadingSpans For(int lineLength, IEnumerable<ScriptToken> lineTokens, int position, bool markCurrent = true)
    {
        var said = lineTokens.Where(t => t.Index <= position).ToList();
        int currentStart = -1, currentEnd = -1;
        var current = said.FirstOrDefault(t => t.Index == position);
        if (current is not null)
        {
            // One written word can give several tokens ("25th" is "twenty fifth"): they share the span.
            currentStart = current.CharStart;
            currentEnd = Math.Min(lineLength, current.CharStart + current.CharLength);
        }
        int saidEnd = 0;
        foreach (var t in said)
        {
            if (current is not null && t.CharStart == current.CharStart) continue;
            saidEnd = Math.Max(saidEnd, Math.Min(lineLength, t.CharStart + t.CharLength));
        }

        if (currentStart < 0 || !markCurrent)
        {
            int past = Math.Max(saidEnd, currentEnd);
            return new ReadingSpans(past, past, past);
        }
        // Text between the previous word and the current one (spaces, punctuation) counts as said.
        currentStart = Math.Max(currentStart, saidEnd);
        return new ReadingSpans(currentStart, currentStart, Math.Max(currentStart, currentEnd));
    }

    /// <summary>Next style for the Ctrl+H cycle.</summary>
    public static HighlightStyle Next(HighlightStyle style) => style switch
    {
        HighlightStyle.WordAndLine => HighlightStyle.Word,
        HighlightStyle.Word => HighlightStyle.Line,
        HighlightStyle.Line => HighlightStyle.Off,
        _ => HighlightStyle.WordAndLine,
    };

    public static bool ShowsWord(HighlightStyle style) => style is HighlightStyle.WordAndLine or HighlightStyle.Word;

    public static bool ShowsLine(HighlightStyle style) => style is HighlightStyle.WordAndLine or HighlightStyle.Line;
}
