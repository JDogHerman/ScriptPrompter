using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class ScriptEditorTests
{
    private static readonly ScriptDocument Doc = ScriptParser.Parse(
        "Good evening and welcome\n" +            // tokens 0-3
        "[Walk to the desk]\n" +
        "Tonight we celebrate a great year\n" +    // tokens 4-9
        "Thank you all for coming");               // tokens 10-14

    [Fact]
    public void Text_round_trips()
    {
        var again = ScriptParser.Parse(ScriptEditor.TextOf(Doc));
        Assert.Equal(Doc.Tokens.Select(t => t.Text), again.Tokens.Select(t => t.Text));
        Assert.Equal(Doc.Lines.Count, again.Lines.Count);
    }

    [Fact]
    public void Editing_a_later_line_keeps_the_place_exactly()
    {
        var edited = ScriptEditor.ReplaceLine(Doc, 3, "Thank you so much for coming tonight");
        Assert.Equal(6, ScriptEditor.MapPosition(Doc, edited, 6));
        Assert.Equal("we", edited.Tokens[5].Text);
    }

    [Fact]
    public void Editing_an_earlier_line_shifts_the_place_with_its_words()
    {
        var edited = ScriptEditor.ReplaceLine(Doc, 0, "Good evening everyone and a warm welcome");
        int mapped = ScriptEditor.MapPosition(Doc, edited, 11); // "you"
        Assert.Equal("you", edited.Tokens[mapped].Text);
        Assert.Equal(14, mapped);
    }

    [Fact]
    public void Editing_the_current_line_keeps_the_last_surviving_word()
    {
        // Reading "Tonight we celebrate a" (position 7), the line is reworded.
        var edited = ScriptEditor.ReplaceLine(Doc, 2, "Tonight we honour a remarkable year");
        int mapped = ScriptEditor.MapPosition(Doc, edited, 7);
        Assert.Equal("a", edited.Tokens[mapped].Text);
    }

    [Fact]
    public void When_none_of_the_line_survives_the_place_is_just_before_it()
    {
        var edited = ScriptEditor.ReplaceLine(Doc, 2, "Something completely different here");
        Assert.Equal(3, ScriptEditor.MapPosition(Doc, edited, 6));
    }

    [Fact]
    public void A_line_can_become_several_lines_or_a_direction()
    {
        var split = ScriptEditor.ReplaceLine(Doc, 2, "Tonight we celebrate\na great year");
        Assert.Equal(Doc.Lines.Count + 1, split.Lines.Count);
        Assert.Equal(Doc.Tokens.Count, split.Tokens.Count);
        Assert.Equal(8, ScriptEditor.MapPosition(Doc, split, 8));

        var direction = ScriptEditor.ReplaceLine(Doc, 2, "[pause]");
        Assert.Equal(3, ScriptEditor.MapPosition(Doc, direction, 6));
        Assert.Equal(5, ScriptEditor.MapPosition(Doc, direction, 11)); // "you" moved back 6 words
    }

    [Fact]
    public void Before_the_first_word_stays_before_the_first_word() =>
        Assert.Equal(-1, ScriptEditor.MapPosition(Doc, ScriptEditor.ReplaceLine(Doc, 0, "Hello"), -1));
}
