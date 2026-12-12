using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Remote;

/// <summary>Everything the phone shows: tracking status, where the speaker is, and places to jump to.</summary>
public sealed record RemoteSnapshot
{
    /// <summary>Raised by one for every change, so the phone can wait for the next one.</summary>
    public long Version { get; init; }

    /// <summary>Changes when a different script is loaded, so the phone rebuilds its section list.</summary>
    public int ScriptId { get; init; }

    public string ScriptName { get; init; } = "";

    public bool HasScript { get; init; }

    public bool Listening { get; init; }

    /// <summary>idle, following, holding or searching (see <see cref="IndicatorLevel"/>).</summary>
    public string Level { get; init; } = "idle";

    /// <summary>The same status wording the window shows.</summary>
    public string Status { get; init; } = "";

    /// <summary>1-based spoken line number, 0 without a script.</summary>
    public int LineNumber { get; init; }

    public int LineCount { get; init; }

    public string CurrentLine { get; init; } = "";

    public string NextLine { get; init; } = "";

    /// <summary>Who is reading now, in a script with two or more speaker labels; empty otherwise.</summary>
    public string Speaker { get; init; } = "";

    /// <summary>Who takes over next, in a script with two or more speaker labels; empty otherwise.</summary>
    public string NextSpeaker { get; init; } = "";

    /// <summary>Scroll look-ahead in words.</summary>
    public double Lead { get; init; }

    public double FontSize { get; init; }

    public IReadOnlyList<ScriptSection> Sections { get; init; } = [];

    public static RemoteSnapshot Empty { get; } = new() { Status = "No script loaded" };

    /// <summary>Builds a snapshot from what the window knows. <see cref="Version"/> is set by <see cref="RemoteHub"/>.</summary>
    public static RemoteSnapshot Create(
        ScriptDocument? doc, int scriptId, string scriptName, int position, bool listening, bool modelLoaded,
        TrackingState state, double lead, double fontSize, IReadOnlyList<ScriptSection>? sections = null)
    {
        if (doc is null || doc.Tokens.Count == 0)
        {
            return Empty with { ScriptId = scriptId, Lead = lead, FontSize = fontSize };
        }
        var (current, next) = ScriptNavigator.LineContext(doc, position);
        var speakers = ScriptSpeakers.For(doc);
        var turn = speakers.IsMultiSpeaker ? speakers.TurnAt(position) : new SpeakerTurn(null, null, -1, 0);
        return new RemoteSnapshot
        {
            ScriptId = scriptId,
            ScriptName = scriptName,
            HasScript = true,
            Listening = listening,
            Level = TrackingIndicator.Level(listening, state).ToString().ToLowerInvariant(),
            Status = TrackingIndicator.Describe(listening, modelLoaded, state),
            LineNumber = ScriptNavigator.ReadingLineNumber(doc, position),
            LineCount = doc.Lines.Count(l => l.IsSpoken),
            CurrentLine = current,
            NextLine = next,
            Speaker = turn.Speaker ?? "",
            NextSpeaker = turn.Next ?? "",
            Lead = lead,
            FontSize = fontSize,
            Sections = sections ?? ScriptNavigator.Sections(doc),
        };
    }
}
