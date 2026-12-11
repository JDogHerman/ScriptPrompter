namespace ScriptPrompter.Core.Script;

/// <summary>One display line of the script as the speaker sees it.</summary>
/// <param name="Index">Zero-based line number.</param>
/// <param name="Text">The line exactly as shown.</param>
/// <param name="IsSpoken">False for stage directions and other text that is shown but not tracked.</param>
public sealed record ScriptLine(int Index, string Text, bool IsSpoken)
{
    /// <summary>The parts of the line inside direction marks, including pieces of directions that span several lines.</summary>
    public IReadOnlyList<DirectionSpan> Directions { get; init; } = [];
}

/// <summary>A normalised word the speaker is expected to say.</summary>
/// <param name="Index">Zero-based token number across the whole script.</param>
/// <param name="Text">Normalised word (see <see cref="TextNormalizer"/>).</param>
/// <param name="LineIndex">The display line it belongs to.</param>
/// <param name="CharStart">Offset of the source word in its line.</param>
/// <param name="CharLength">Length of the source word in its line.</param>
public sealed record ScriptToken(int Index, string Text, int LineIndex, int CharStart, int CharLength);

/// <summary>A parsed script: display lines plus the tokens the tracker aligns against.</summary>
public sealed class ScriptDocument
{
    private readonly int[] _spokenOrdinal;

    public ScriptDocument(IReadOnlyList<ScriptLine> lines, IReadOnlyList<ScriptToken> tokens,
        DirectionMarkers markers = DirectionMarkers.Default)
    {
        Lines = lines;
        Tokens = tokens;
        Markers = markers;
        _spokenOrdinal = new int[lines.Count];
        int n = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].IsSpoken) n++;
            _spokenOrdinal[i] = Math.Max(n, 0);
        }
    }

    public IReadOnlyList<ScriptLine> Lines { get; }

    public IReadOnlyList<ScriptToken> Tokens { get; }

    /// <summary>Which marks enclosed directions when this script was parsed; edits re-parse with the same.</summary>
    public DirectionMarkers Markers { get; }

    /// <summary>Line index for a token position; -1 (before the first word) maps to the first spoken line.</summary>
    public int LineOf(int tokenIndex)
    {
        if (Tokens.Count == 0) return 0;
        if (tokenIndex < 0) return Tokens[0].LineIndex;
        return Tokens[Math.Min(tokenIndex, Tokens.Count - 1)].LineIndex;
    }

    /// <summary>
    /// Which spoken line (0 = first line with words to say) a token position is on. Distances in
    /// spoken lines ignore blank lines and stage directions, so they match what the speaker reads.
    /// </summary>
    public int SpokenLineOf(int tokenIndex) => Lines.Count == 0 ? 0 : _spokenOrdinal[LineOf(tokenIndex)];
}
