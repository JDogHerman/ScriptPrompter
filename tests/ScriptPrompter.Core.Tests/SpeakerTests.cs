using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Remote;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class SpeakerTests
{
    private const string TwoHosts = """
        [Both walk on]
        ALEX: Good evening and welcome.
        I'm Alex.
        SAM: And I'm Sam.

        ALEX:
        Six awards tonight.
        (pause)
        Dr. Smith: is not a label because it is not in capitals.
        SAM: Let's begin.
        """;

    private static ScriptDocument Doc => ScriptParser.Parse(TwoHosts);

    [Fact]
    public void Labels_are_not_tracked_including_a_label_on_its_own_line()
    {
        var words = string.Join(' ', Doc.Tokens.Select(t => t.Text));
        Assert.DoesNotContain("alex six", words);
        Assert.StartsWith("good evening and welcome im alex and im sam six awards tonight", words);
        Assert.False(Doc.Lines[5].IsSpoken); // "ALEX:" alone
    }

    [Fact]
    public void Speakers_are_listed_in_order_of_first_appearance()
    {
        var speakers = ScriptSpeakers.For(Doc);
        Assert.Equal(["ALEX", "SAM"], speakers.Speakers);
        Assert.True(speakers.IsMultiSpeaker);
    }

    [Fact]
    public void A_part_runs_on_until_the_next_label()
    {
        var s = ScriptSpeakers.For(Doc);
        Assert.Null(s.SpeakerOf(0));          // direction before any label
        Assert.Equal("ALEX", s.SpeakerOf(1));
        Assert.Equal("ALEX", s.SpeakerOf(2)); // continuation line
        Assert.Equal("SAM", s.SpeakerOf(3));
        Assert.Equal("SAM", s.SpeakerOf(4));  // blank line keeps the part
        Assert.Equal("ALEX", s.SpeakerOf(6));
        Assert.Equal("ALEX", s.SpeakerOf(7)); // direction inside a part
        Assert.Equal("ALEX", s.SpeakerOf(8)); // mixed case is not a label
        Assert.Equal("SAM", s.SpeakerOf(9));
    }

    [Fact]
    public void Label_ranges_cover_the_name_and_colon()
    {
        var s = ScriptSpeakers.For(Doc);
        var (start, length) = s.LabelOf(1);
        Assert.Equal("ALEX:", Doc.Lines[1].Text.Substring(start, length));
        Assert.Equal((0, 0), s.LabelOf(2));
        Assert.Equal("ALEX:", Doc.Lines[5].Text.Substring(s.LabelOf(5).Start, s.LabelOf(5).Length));
    }

    [Theory]
    [InlineData("HOST: Good evening", "HOST")]
    [InlineData("  MARY  JANE : Hello", "MARY JANE")]
    [InlineData("DR. SMITH:", "DR. SMITH")]
    [InlineData("O'BRIEN: Right", "O'BRIEN")]
    public void Label_names_are_cleaned(string line, string name)
    {
        Assert.Equal(name, ScriptParser.MatchSpeakerLabel(line)?.Name);
    }

    [Theory]
    [InlineData("Host: lower case")]
    [InlineData("The time is 9:30 tonight")]
    [InlineData("AT 9:30 we eat")]
    [InlineData("WELCOME:everyone")]
    public void Ordinary_lines_are_not_labels(string line)
    {
        Assert.Null(ScriptParser.MatchSpeakerLabel(line));
    }

    [Fact]
    public void Turn_says_who_is_speaking_and_who_is_next()
    {
        var doc = Doc;
        var s = ScriptSpeakers.For(doc);
        // Before the first word: Alex is up, Sam after one more line.
        var start = s.TurnAt(-1);
        Assert.Equal("ALEX", start.Speaker);
        Assert.Equal("SAM", start.Next);
        Assert.Equal(1, start.SpokenLinesUntilNext);

        // Last word of "I'm Alex.": the reading line moves on to Sam's.
        int endOfAlex = doc.Tokens.Last(t => t.LineIndex == 2).Index;
        var handover = s.TurnAt(endOfAlex);
        Assert.Equal("SAM", handover.Speaker);
        Assert.Equal("ALEX", handover.Next);
        Assert.Equal(0, handover.SpokenLinesUntilNext);

        // In Alex's second part, past the direction and the mixed-case line, Sam is last.
        int six = doc.Tokens.First(t => t.LineIndex == 6).Index;
        var second = s.TurnAt(six);
        Assert.Equal("ALEX", second.Speaker);
        Assert.Equal("SAM", second.Next);
        Assert.Equal(9, second.NextLine);
        Assert.Equal(1, second.SpokenLinesUntilNext);

        var last = s.TurnAt(doc.Tokens.Count - 1);
        Assert.Equal("SAM", last.Speaker);
        Assert.Null(last.Next);
    }

    [Fact]
    public void My_part_marks_other_speakers_lines()
    {
        var s = ScriptSpeakers.For(Doc);
        Assert.False(s.IsOthers(1, null));
        Assert.False(s.IsOthers(1, "alex"));
        Assert.True(s.IsOthers(3, "ALEX"));
        Assert.False(s.IsOthers(0, "ALEX")); // before any label: everyone's
    }

    [Fact]
    public void One_speaker_or_none_is_not_multi_speaker()
    {
        Assert.False(ScriptSpeakers.For(ScriptParser.Parse("HOST: Hello\nAnd welcome.")).IsMultiSpeaker);
        Assert.Empty(ScriptSpeakers.For(ScriptParser.Parse("Hello and welcome.")).Speakers);
    }

    [Fact]
    public void Tracking_carries_on_across_speakers_on_one_microphone()
    {
        // The aligner only sees words: one speaker's line flows into the next speaker's.
        var doc = Doc;
        var aligner = new WordAligner(doc);
        foreach (var word in "good evening and welcome im alex and im sam six awards tonight".Split(' '))
        {
            aligner.Accept(word);
        }
        Assert.Equal(doc.Tokens.First(t => t.Text == "tonight").Index, aligner.Position);
    }

    [Fact]
    public void Remote_snapshot_carries_the_turn_for_a_multi_speaker_script()
    {
        var snap = RemoteSnapshot.Create(Doc, 1, "awards.txt", -1, false, true, TrackingState.Waiting, 2, 48);
        Assert.Equal("ALEX", snap.Speaker);
        Assert.Equal("SAM", snap.NextSpeaker);

        var single = RemoteSnapshot.Create(ScriptParser.Parse("HOST: Hello there"), 1, "a.txt", -1, false, true, TrackingState.Waiting, 2, 48);
        Assert.Equal("", single.Speaker);
    }
}
