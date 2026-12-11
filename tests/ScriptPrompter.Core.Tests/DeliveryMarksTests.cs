using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class DeliveryMarksTests
{
    private static string Shown(string line) => string.Concat(DeliveryMarks.Segment(line).Select(s => s.Kind switch
    {
        SegmentKind.Hidden => "",
        SegmentKind.Cue => $"<{s.Label}>",
        SegmentKind.Emphasis => $"_{line.Substring(s.Start, s.Length)}_",
        SegmentKind.Direction => $"{{{line.Substring(s.Start, s.Length)}}}",
        _ => line.Substring(s.Start, s.Length),
    }));

    [Fact]
    public void Segments_cover_every_character_in_order()
    {
        const string line = "Good **evening** [pause] everyone // (wave) and *welcome*.";
        var segments = DeliveryMarks.Segment(line);
        Assert.Equal(0, segments[0].Start);
        for (int i = 1; i < segments.Count; i++) Assert.Equal(segments[i - 1].End, segments[i].Start);
        Assert.Equal(line.Length, segments[^1].End);
    }

    [Fact]
    public void Known_cues_become_markers_and_other_brackets_stay_directions()
    {
        Assert.Equal("Good evening <⏸ PAUSE> everyone {(wave)}", Shown("Good evening [pause] everyone (wave)"));
        Assert.Equal("Now <▼ SLOW DOWN>here", Shown("Now [Slow down]here"));
    }

    [Fact]
    public void Slashes_are_pause_marks_but_not_inside_words()
    {
        Assert.Equal("Thank you <⏸ PAUSE> and goodnight", Shown("Thank you // and goodnight"));
        Assert.Equal("Thank you <⏸ PAUSE> and", Shown("Thank you / and"));
        Assert.Equal("either and/or", Shown("either and/or"));
    }

    [Fact]
    public void Emphasis_hides_the_asterisks()
    {
        Assert.Equal("This is _really_ big and _very important_.", Shown("This is *really* big and **very important**."));
        Assert.Equal("2 * 3 * 4", Shown("2 * 3 * 4")); // multiplication, not emphasis
    }

    [Fact]
    public void Marks_do_not_change_what_is_tracked()
    {
        var plain = ScriptParser.Parse("Good evening everyone and welcome");
        var marked = ScriptParser.Parse("Good **evening** [pause] everyone // and *welcome*");
        Assert.Equal(plain.Tokens.Select(t => t.Text), marked.Tokens.Select(t => t.Text));
    }

    [Fact]
    public void Tracked_words_keep_their_offsets_inside_emphasis()
    {
        const string line = "Say **this** now";
        var doc = ScriptParser.Parse(line);
        var token = doc.Tokens[1];
        Assert.Equal("this", line.Substring(token.CharStart, token.CharLength));
        var seg = DeliveryMarks.Segment(line).Single(s => s.Kind == SegmentKind.Emphasis);
        Assert.InRange(token.CharStart, seg.Start, seg.End - 1);
    }

    [Theory]
    [InlineData("[pause]", "⏸ PAUSE")]
    [InlineData("  (Breathe) ", "◦ BREATHE")]
    [InlineData("//", "⏸ PAUSE")]
    [InlineData("[Walk to the desk]", null)]
    public void Whole_line_cues(string line, string? expected) => Assert.Equal(expected, DeliveryMarks.WholeLineCue(line));
}
