namespace ScriptPrompter.Core.Remote;

/// <summary>What the phone remote can ask the prompter to do.</summary>
public enum RemoteCommandKind
{
    /// <summary>Start if paused, pause if running (the big button).</summary>
    Toggle,
    Start,
    Pause,
    NextLine,
    PreviousLine,
    /// <summary>Forward several lines (Page Down).</summary>
    Forward,
    /// <summary>Back several lines (Page Up).</summary>
    Back,
    /// <summary>Back to the first word.</summary>
    Restart,
    /// <summary>Jump to the start of a display line; <see cref="RemoteCommand.Line"/> says which.</summary>
    JumpToLine,
    /// <summary>Scroll further ahead of the voice.</summary>
    LeadMore,
    LeadLess,
    TextBigger,
    TextSmaller,
}

/// <param name="Kind">The action.</param>
/// <param name="Line">Display line for <see cref="RemoteCommandKind.JumpToLine"/>; otherwise unused.</param>
public readonly record struct RemoteCommand(RemoteCommandKind Kind, int Line = 0)
{
    private static readonly Dictionary<string, RemoteCommandKind> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["toggle"] = RemoteCommandKind.Toggle,
        ["start"] = RemoteCommandKind.Start,
        ["pause"] = RemoteCommandKind.Pause,
        ["next"] = RemoteCommandKind.NextLine,
        ["previous"] = RemoteCommandKind.PreviousLine,
        ["forward"] = RemoteCommandKind.Forward,
        ["back"] = RemoteCommandKind.Back,
        ["restart"] = RemoteCommandKind.Restart,
        ["jump"] = RemoteCommandKind.JumpToLine,
        ["lead-more"] = RemoteCommandKind.LeadMore,
        ["lead-less"] = RemoteCommandKind.LeadLess,
        ["text-bigger"] = RemoteCommandKind.TextBigger,
        ["text-smaller"] = RemoteCommandKind.TextSmaller,
    };

    /// <summary>Parses the name the phone page sends ("next", "jump" with a line, ...).</summary>
    public static bool TryParse(string? name, string? line, out RemoteCommand command)
    {
        command = default;
        if (name is null || !Names.TryGetValue(name, out var kind)) return false;
        if (kind != RemoteCommandKind.JumpToLine)
        {
            command = new RemoteCommand(kind);
            return true;
        }
        if (!int.TryParse(line, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)) return false;
        command = new RemoteCommand(kind, index);
        return true;
    }
}
