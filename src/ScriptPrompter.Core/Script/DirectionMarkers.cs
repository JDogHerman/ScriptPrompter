namespace ScriptPrompter.Core.Script;

/// <summary>Which pairs of marks enclose text that is shown but not spoken (stage directions).</summary>
[Flags]
public enum DirectionMarkers
{
    None = 0,
    /// <summary><c>[square brackets]</c></summary>
    Brackets = 1,
    /// <summary><c>(parentheses)</c>; turn off for scripts that use them in spoken text.</summary>
    Parentheses = 2,
    /// <summary><c>{braces}</c></summary>
    Braces = 4,
    /// <summary><c>&lt;angle brackets&gt;</c></summary>
    AngleBrackets = 8,
    /// <summary>Square brackets and parentheses, as before this was a setting.</summary>
    Default = Brackets | Parentheses,
}

/// <summary>
/// A run of a line's characters inside a direction.
/// </summary>
/// <param name="Start">Offset in the line's text.</param>
/// <param name="Length">Number of characters.</param>
/// <param name="Complete">True when both the opening and the closing mark are on this line, so the run is
/// a whole direction such as <c>[pause]</c>; false for a piece of a direction that spans several lines.</param>
public readonly record struct DirectionSpan(int Start, int Length, bool Complete)
{
    public int End => Start + Length;
}

public static class DirectionMarkerChars
{
    private static readonly (DirectionMarkers Marker, char Open, char Close)[] Pairs =
    [
        (DirectionMarkers.Brackets, '[', ']'),
        (DirectionMarkers.Parentheses, '(', ')'),
        (DirectionMarkers.Braces, '{', '}'),
        (DirectionMarkers.AngleBrackets, '<', '>'),
    ];

    /// <summary>The closing mark for <paramref name="c"/> when it opens an enabled direction, otherwise null.</summary>
    public static char? CloserFor(char c, DirectionMarkers markers)
    {
        foreach (var (marker, open, close) in Pairs)
        {
            if (c == open && markers.HasFlag(marker)) return close;
        }
        return null;
    }

    /// <summary>True when <paramref name="c"/> closes an enabled direction.</summary>
    public static bool IsCloser(char c, DirectionMarkers markers)
    {
        foreach (var (marker, _, close) in Pairs)
        {
            if (c == close && markers.HasFlag(marker)) return true;
        }
        return false;
    }

    /// <summary>True when the text is one enabled pair from first to last character, such as "[pause]".</summary>
    public static bool IsWrapped(string t, DirectionMarkers markers) =>
        t.Length > 1 && CloserFor(t[0], markers) == t[^1];
}
