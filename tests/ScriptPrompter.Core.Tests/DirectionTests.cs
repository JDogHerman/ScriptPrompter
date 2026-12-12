using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class DirectionTests
{
    private static string Words(ScriptDocument doc) => string.Join(' ', doc.Tokens.Select(t => t.Text));

    /// <summary>Each line with its directions in braces, as the prompter draws them.</summary>
    private static string Shown(ScriptLine line) => string.Concat(DeliveryMarks.Segment(line.Text, line.Directions).Select(s => s.Kind switch
    {
        SegmentKind.Direction => $"{{{line.Text.Substring(s.Start, s.Length)}}}",
        SegmentKind.Cue => $"<{s.Label}>",
        _ => line.Text.Substring(s.Start, s.Length),
    }));

    [Fact]
    public void A_direction_spanning_several_lines_is_not_tracked()
    {
        var doc = ScriptParser.Parse("""
            Good evening everyone. [Walk slowly
            to the desk and
            sit down] Thank you for coming.
            """);

        Assert.Equal("good evening everyone thank you for coming", Words(doc));
        Assert.True(doc.Lines[0].IsSpoken);
        Assert.False(doc.Lines[1].IsSpoken);
        Assert.True(doc.Lines[2].IsSpoken);
        Assert.Equal("Good evening everyone. {[Walk slowly}", Shown(doc.Lines[0]));
        Assert.Equal("{sit down]} Thank you for coming.", Shown(doc.Lines[2]));
        Assert.All(doc.Lines.SelectMany(l => l.Directions), d => Assert.False(d.Complete));
    }

    [Fact]
    public void A_whole_line_direction_over_two_lines_is_a_direction_line_both_times()
    {
        var doc = ScriptParser.Parse("(Lights fade,\nmusic rises)\nWelcome back.");
        Assert.False(doc.Lines[0].IsSpoken);
        Assert.False(doc.Lines[1].IsSpoken);
        Assert.Equal("welcome back", Words(doc));
        Assert.Equal(2, doc.LineOf(-1));
    }

    [Fact]
    public void An_unclosed_mark_is_ordinary_text_and_never_hides_the_rest()
    {
        var doc = ScriptParser.Parse("Point one (of three\nand point two.\n\nPoint three.");
        Assert.Equal("point one of three and point two point three", Words(doc));
        Assert.All(doc.Lines, l => Assert.Empty(l.Directions));
    }

    [Fact]
    public void A_blank_line_ends_a_paragraph_so_marks_do_not_pair_across_it()
    {
        var doc = ScriptParser.Parse("Start here [note\n\nend] of story.");
        Assert.Equal("start here note end of story", Words(doc));
    }

    [Fact]
    public void Inline_directions_and_cues_keep_working()
    {
        var doc = ScriptParser.Parse("Good evening (wave) everyone [pause] and welcome.");
        Assert.Equal("good evening everyone and welcome", Words(doc));
        Assert.Equal("Good evening {(wave)} everyone <⏸ PAUSE> and welcome.", Shown(doc.Lines[0]));
    }

    [Fact]
    public void Adjacent_cues_stay_separate_markers()
    {
        var doc = ScriptParser.Parse("Hello [pause][smile] there");
        Assert.Equal("Hello <⏸ PAUSE><☺ SMILE> there", Shown(doc.Lines[0]));
    }

    [Fact]
    public void Nested_marks_make_one_direction()
    {
        var doc = ScriptParser.Parse("Say this [aside (quietly) to camera] and this");
        Assert.Equal("say this and this", Words(doc));
        Assert.Single(doc.Lines[0].Directions);
        Assert.Equal("Say this {[aside (quietly) to camera]} and this", Shown(doc.Lines[0]));
    }

    [Fact]
    public void A_closing_mark_of_another_kind_does_not_end_a_direction()
    {
        var doc = ScriptParser.Parse("one [two) three] four");
        Assert.Equal("one four", Words(doc));
    }

    [Fact]
    public void Parentheses_can_be_turned_off_for_scripts_that_speak_them()
    {
        const string text = "The total (before tax) is ten dollars [pause]";
        Assert.Equal("the total is ten dollars", Words(ScriptParser.Parse(text)));

        var doc = ScriptParser.Parse(text, DirectionMarkers.Brackets);
        Assert.Equal("the total before tax is ten dollars", Words(doc));
        Assert.Equal("The total (before tax) is ten dollars <⏸ PAUSE>", Shown(doc.Lines[0]));
    }

    [Fact]
    public void Braces_and_angle_brackets_can_be_turned_on()
    {
        const string text = "Hello {beat} there <points> friend";
        Assert.Equal("hello beat there points friend", Words(ScriptParser.Parse(text)));

        var doc = ScriptParser.Parse(text, DirectionMarkers.Default | DirectionMarkers.Braces | DirectionMarkers.AngleBrackets);
        Assert.Equal("hello there friend", Words(doc));
        Assert.Equal("Hello <⏸ BEAT> there {<points>} friend", Shown(doc.Lines[0]));
        Assert.Equal("⏸ PAUSE", DeliveryMarks.WholeLineCue("{pause}", DirectionMarkers.Braces));
        Assert.Null(DeliveryMarks.WholeLineCue("{pause}"));
    }

    [Fact]
    public void No_markers_tracks_everything()
    {
        var doc = ScriptParser.Parse("[Lights up]\nHello (wave)", DirectionMarkers.None);
        Assert.Equal("lights up hello wave", Words(doc));
    }

    [Fact]
    public void Line_edits_keep_the_markers_and_a_marker_change_keeps_the_place()
    {
        var doc = ScriptParser.Parse("one two (three) four\nfive six seven", DirectionMarkers.Brackets);
        Assert.Equal(DirectionMarkers.Brackets, doc.Markers);
        var edited = ScriptEditor.ReplaceLine(doc, 1, "five six (seven)");
        Assert.Equal(DirectionMarkers.Brackets, edited.Markers);
        Assert.Equal("one two three four five six seven", Words(edited));

        // At "five" (token 4); turning parentheses on removes "three" before it.
        var after = ScriptEditor.WithMarkers(doc, DirectionMarkers.Default);
        Assert.Equal("one two four five six seven", Words(after));
        Assert.Equal("five", after.Tokens[ScriptEditor.MapPosition(doc, after, 4)].Text);
    }

    [Fact]
    public void Speaker_labels_still_skip_alongside_directions()
    {
        var doc = ScriptParser.Parse("HOST: (smiling) Good evening.");
        Assert.Equal("good evening", Words(doc));
    }

    [Fact]
    public void A_multi_line_direction_is_one_section_for_the_phone_remote()
    {
        var doc = ScriptParser.Parse("[PART ONE]\nHello there.\n(Walk over\nto the desk)\nGoodbye now.");
        var sections = Tracking.ScriptNavigator.Sections(doc);
        Assert.Equal([0, 2], sections.Select(s => s.LineIndex));
    }
}
