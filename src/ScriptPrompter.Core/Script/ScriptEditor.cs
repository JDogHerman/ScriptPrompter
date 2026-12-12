namespace ScriptPrompter.Core.Script;

/// <summary>
/// Live script edits: replaces lines of a parsed script and carries the speaker's place across to
/// the new version, so a line can be fixed mid-run without losing the place.
/// </summary>
public static class ScriptEditor
{
    /// <summary>The script's text, one line per display line (what <see cref="ScriptParser.Parse"/> was given, without trailing spaces).</summary>
    public static string TextOf(ScriptDocument doc) => string.Join('\n', doc.Lines.Select(l => l.Text));

    /// <summary>
    /// Replaces display line <paramref name="lineIndex"/> with <paramref name="newText"/> (which may hold
    /// several lines, or be empty to leave a blank line) and re-parses.
    /// </summary>
    public static ScriptDocument ReplaceLine(ScriptDocument doc, int lineIndex, string newText)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lineIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lineIndex, doc.Lines.Count);
        var lines = doc.Lines.Select(l => l.Text).ToList();
        lines[lineIndex] = newText.Replace("\r\n", "\n").Replace('\r', '\n');
        return ScriptParser.Parse(string.Join('\n', lines), doc.Markers);
    }

    /// <summary>The same script parsed with other direction marks (the setting changed).</summary>
    public static ScriptDocument WithMarkers(ScriptDocument doc, DirectionMarkers markers) =>
        ScriptParser.Parse(TextOf(doc), markers);

    /// <summary>
    /// Where <paramref name="position"/> in <paramref name="before"/> is in <paramref name="after"/>.
    /// Unchanged words keep their place; inside a changed stretch, the place goes to the last word at or
    /// before it that is still there, or to just before the changed stretch when none is.
    /// </summary>
    public static int MapPosition(ScriptDocument before, ScriptDocument after, int position)
    {
        if (position < 0) return -1;
        var a = before.Tokens;
        var b = after.Tokens;
        if (b.Count == 0) return -1;
        position = Math.Min(position, a.Count - 1);

        int prefix = 0;
        while (prefix < a.Count && prefix < b.Count && a[prefix].Text == b[prefix].Text) prefix++;
        if (position < prefix) return position;

        int suffix = 0;
        while (suffix < a.Count - prefix && suffix < b.Count - prefix && a[a.Count - 1 - suffix].Text == b[b.Count - 1 - suffix].Text) suffix++;
        if (position >= a.Count - suffix) return position + (b.Count - a.Count);

        // The changed stretch: old [prefix, a.Count - suffix), new [prefix, b.Count - suffix). Usually a
        // single line, so a plain longest-common-subsequence table is small.
        int n = a.Count - suffix - prefix, m = b.Count - suffix - prefix;
        var lcs = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
            {
                lcs[i, j] = a[prefix + i].Text == b[prefix + j].Text
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        int mapped = prefix - 1;
        int x = 0, y = 0;
        while (x < n && y < m && prefix + x <= position)
        {
            if (a[prefix + x].Text == b[prefix + y].Text)
            {
                mapped = prefix + y;
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) x++;
            else y++;
        }
        return mapped;
    }
}
