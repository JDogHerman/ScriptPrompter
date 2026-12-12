using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Script;

/// <summary>Who is speaking at a place in the script, and who speaks next.</summary>
/// <param name="Speaker">The speaker of the line being read; null before the first label.</param>
/// <param name="Next">The next different speaker, or null if this speaker reads to the end.</param>
/// <param name="NextLine">The display line where <paramref name="Next"/> starts; -1 when there is none.</param>
/// <param name="SpokenLinesUntilNext">Spoken lines still to read before the handover (0 when the next spoken line is theirs).</param>
public sealed record SpeakerTurn(string? Speaker, string? Next, int NextLine, int SpokenLinesUntilNext);

/// <summary>
/// Speaker parts in a script with more than one reader. A line starting with a speaker label in
/// capitals ("HOST: Good evening", or "MARY JANE:" on a line of its own) starts that speaker's part,
/// and it runs on through later lines until the next label. Labels are display only: the tracker
/// follows the words, whoever says them, so speakers sharing one microphone can take turns and the
/// prompter keeps up. This class only says who owns each line, for colours and turn cues.
/// </summary>
public sealed class ScriptSpeakers
{
    private readonly string?[] _lineSpeaker;
    private readonly (int Start, int Length)[] _labels;
    private readonly ScriptDocument _doc;

    private ScriptSpeakers(ScriptDocument doc)
    {
        _doc = doc;
        _lineSpeaker = new string?[doc.Lines.Count];
        _labels = new (int, int)[doc.Lines.Count];
        var speakers = new List<string>();
        string? current = null;
        foreach (var line in doc.Lines)
        {
            if (ScriptParser.MatchSpeakerLabel(line.Text) is { } label)
            {
                current = label.Name;
                _labels[line.Index] = (label.Start, label.Length);
                if (!speakers.Contains(current)) speakers.Add(current);
            }
            _lineSpeaker[line.Index] = current;
        }
        Speakers = speakers;
    }

    /// <summary>Speaker names in order of first appearance, upper case with single spaces ("HOST", "DR. SMITH").</summary>
    public IReadOnlyList<string> Speakers { get; }

    /// <summary>True when the script has two or more speakers, so speaker colours and cues are worth showing.</summary>
    public bool IsMultiSpeaker => Speakers.Count >= 2;

    public static ScriptSpeakers For(ScriptDocument doc) => new(doc);

    /// <summary>The speaker whose part a display line belongs to; null before the first label.</summary>
    public string? SpeakerOf(int lineIndex) =>
        lineIndex >= 0 && lineIndex < _lineSpeaker.Length ? _lineSpeaker[lineIndex] : null;

    /// <summary>Position of a speaker's number in <see cref="Speakers"/> (for its colour); -1 for none.</summary>
    public int ColourIndexOf(string? speaker) => speaker is null ? -1 : IndexOf(speaker);

    /// <summary>The label at the start of a line, as a character range of its text; length 0 when there is none.</summary>
    public (int Start, int Length) LabelOf(int lineIndex) =>
        lineIndex >= 0 && lineIndex < _labels.Length ? _labels[lineIndex] : (0, 0);

    /// <summary>
    /// True for a line that belongs to someone other than <paramref name="myPart"/>, so the window
    /// can show it as a cue. Lines before any label, and every line when no part is chosen, are mine.
    /// </summary>
    public bool IsOthers(int lineIndex, string? myPart)
    {
        if (string.IsNullOrEmpty(myPart)) return false;
        var speaker = SpeakerOf(lineIndex);
        return speaker is not null && !string.Equals(speaker, myPart, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Who is reading at <paramref name="position"/> (last word heard) and who takes over next.</summary>
    public SpeakerTurn TurnAt(int position)
    {
        if (_doc.Tokens.Count == 0) return new SpeakerTurn(null, null, -1, 0);
        int line = ScriptNavigator.ReadingLine(_doc, position);
        var speaker = SpeakerOf(line);
        int spokenBetween = 0;
        for (int li = line + 1; li < _doc.Lines.Count; li++)
        {
            var other = SpeakerOf(li);
            if (other is not null && other != speaker)
            {
                // The handover is at the next label; count only spoken lines still to read before it.
                return new SpeakerTurn(speaker, other, li, spokenBetween);
            }
            if (_doc.Lines[li].IsSpoken) spokenBetween++;
        }
        return new SpeakerTurn(speaker, null, -1, 0);
    }

    private int IndexOf(string speaker)
    {
        for (int i = 0; i < Speakers.Count; i++)
        {
            if (string.Equals(Speakers[i], speaker, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }
}
