using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tracking;

/// <summary>A place the speaker can jump to: a heading or direction line, or the start of a paragraph.</summary>
/// <param name="LineIndex">Display line to jump to.</param>
/// <param name="Title">Short label for a list (the direction text, or the paragraph's first words).</param>
public sealed record ScriptSection(int LineIndex, string Title);

/// <summary>
/// Manual moves through a script, shared by the window (keys, wheel, clicks) and the phone remote,
/// so both move the place in exactly the same way. All positions are token positions as used by
/// <see cref="TrackingSession.Seek"/>: -1 is before the first word.
/// </summary>
public static class ScriptNavigator
{
    /// <summary>The position just before the first word of a line (or the next line that has words).</summary>
    public static int PositionForLine(ScriptDocument doc, int lineIndex)
    {
        if (doc.Tokens.Count == 0) return -1;
        lineIndex = Math.Clamp(lineIndex, 0, Math.Max(0, doc.Lines.Count - 1));
        var first = doc.Tokens.FirstOrDefault(t => t.LineIndex >= lineIndex);
        return first is null ? doc.Tokens.Count - 1 : first.Index - 1;
    }

    /// <summary>Moves by spoken lines from the current position, skipping blank lines and directions.</summary>
    public static int MoveLines(ScriptDocument doc, int position, int delta)
    {
        if (doc.Tokens.Count == 0) return -1;
        var spoken = doc.Lines.Where(l => l.IsSpoken).Select(l => l.Index).ToList();
        int current = spoken.IndexOf(doc.LineOf(Math.Max(position, 0)));
        int target = Math.Clamp(current + delta, 0, spoken.Count - 1);
        return PositionForLine(doc, spoken[target]);
    }

    /// <summary>True for the second and later lines of a direction that spans several lines.</summary>
    private static bool ContinuesDirection(ScriptDocument doc, int line) =>
        doc.Lines[line].Directions is [{ Start: 0, Complete: false }, ..]
        && line > 0 && doc.Lines[line - 1].Directions is [.., { Complete: false } last]
        && last.End == doc.Lines[line - 1].Text.Length;

    /// <summary>
    /// Places to jump to. Direction or heading lines ("[INTRO]", "(Part two)", Markdown and Word
    /// headings once imported) come first; delivery cues on their own line ("[pause]") are not sections.
    /// A script with none falls back to its paragraphs (spoken lines after a blank line, plus the first line).
    /// </summary>
    public static IReadOnlyList<ScriptSection> Sections(ScriptDocument doc, int maxTitleLength = 48)
    {
        var headings = doc.Lines
            .Where(l => !l.IsSpoken && l.Text.Trim().Length > 0 && !ContinuesDirection(doc, l.Index)
                && DeliveryMarks.WholeLineCue(l.Text) is null && !Osc.OscCues.IsCueMarker(l.Text.Trim())) // [pause] and [CUE 3] lines are not headings
            .Select(l => new ScriptSection(l.Index, Shorten(Unwrap(l.Text.Trim()), maxTitleLength)))
            .ToList();
        if (headings.Count > 0) return headings;

        var paragraphs = new List<ScriptSection>();
        bool afterBlank = true;
        foreach (var line in doc.Lines)
        {
            if (line.Text.Trim().Length == 0)
            {
                afterBlank = true;
                continue;
            }
            if (afterBlank && line.IsSpoken) paragraphs.Add(new ScriptSection(line.Index, Shorten(line.Text.Trim(), maxTitleLength)));
            afterBlank = false;
        }
        return paragraphs;
    }

    /// <summary>
    /// Index into <paramref name="sections"/> of the section the speaker is in: the last one starting
    /// at or before the line being read, or -1 when reading comes before the first section.
    /// </summary>
    public static int CurrentSection(ScriptDocument doc, IReadOnlyList<ScriptSection> sections, int position)
    {
        int line = ReadingLine(doc, position);
        int current = -1;
        for (int i = 0; i < sections.Count && sections[i].LineIndex <= line; i++) current = i;
        return current;
    }

    /// <summary>
    /// Position for moving <paramref name="delta"/> sections from the current one (a pedal or hotkey).
    /// Back by one from part way into a section goes to its start first, like a music player's back
    /// button; at the start of a section it goes to the one before. Stays put when there are no sections.
    /// </summary>
    public static int MoveSections(ScriptDocument doc, IReadOnlyList<ScriptSection> sections, int position, int delta)
    {
        if (sections.Count == 0 || delta == 0) return position;
        int current = CurrentSection(doc, sections, position);
        int target;
        if (delta > 0)
        {
            target = current + delta;
            if (target >= sections.Count) return position; // already in the last section
        }
        else
        {
            bool atStart = current >= 0 && position <= PositionForLine(doc, sections[current].LineIndex);
            target = current + delta + (atStart || current < 0 ? 0 : 1);
        }
        target = Math.Clamp(target, 0, sections.Count - 1);
        return PositionForLine(doc, sections[target].LineIndex);
    }

    /// <summary>
    /// The display line the speaker is reading: the line of the last word said, or the next spoken
    /// line once every word of it has been said (a jump to a line leaves the position on the word
    /// before it, which is the end of the previous line).
    /// </summary>
    public static int ReadingLine(ScriptDocument doc, int position)
    {
        if (doc.Tokens.Count == 0) return 0;
        position = Math.Min(position, doc.Tokens.Count - 1);
        int line = doc.LineOf(Math.Max(position, 0));
        bool lineFinished = position >= 0 && position < doc.Tokens.Count - 1 && doc.Tokens[position + 1].LineIndex != line;
        return lineFinished ? doc.Tokens[position + 1].LineIndex : line;
    }

    /// <summary>1-based number of the spoken line being read, counting only lines with words to say.</summary>
    public static int ReadingLineNumber(ScriptDocument doc, int position)
    {
        int line = ReadingLine(doc, position);
        return doc.Lines.Take(line + 1).Count(l => l.IsSpoken);
    }

    /// <summary>The spoken line being read and the one after it, for a small remote display.</summary>
    public static (string Current, string Next) LineContext(ScriptDocument doc, int position)
    {
        if (doc.Tokens.Count == 0) return ("", "");
        int line = ReadingLine(doc, position);
        int next = line + 1;
        while (next < doc.Lines.Count && !doc.Lines[next].IsSpoken) next++;
        return (doc.Lines[line].Text.Trim(), next < doc.Lines.Count ? doc.Lines[next].Text.Trim() : "");
    }

    private static string Unwrap(string text) =>
        text.Length > 2 && ((text[0] == '[' && text[^1] == ']') || (text[0] == '(' && text[^1] == ')'))
            ? text[1..^1].Trim()
            : text;

    /// <summary>Cuts at a word boundary where there is one, and marks the cut with an ellipsis.</summary>
    private static string Shorten(string text, int max)
    {
        if (text.Length <= max) return text;
        int cut = text.LastIndexOf(' ', max - 1);
        return text[..(cut > 10 ? cut : max - 1)].TrimEnd() + "…";
    }
}
