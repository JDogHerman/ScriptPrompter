using ScriptPrompter.Core.Display;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class ReadingSpansTests
{
    private static (string Text, List<ScriptToken> Tokens) Line(string text)
    {
        var doc = ScriptParser.Parse(text);
        return (doc.Lines[0].Text, doc.Tokens.ToList());
    }

    [Fact]
    public void Before_the_line_everything_is_future()
    {
        var (text, tokens) = Line("Fourscore and seven years ago");
        Assert.Equal(new ReadingSpans(0, 0, 0), ReadingSpans.For(text.Length, tokens, -1));
    }

    [Fact]
    public void Current_word_sits_between_past_and_future()
    {
        var (text, tokens) = Line("Fourscore and seven years ago");
        var s = ReadingSpans.For(text.Length, tokens, 2); // "seven"
        Assert.Equal("Fourscore and ", text[..s.PastEnd]);
        Assert.Equal("seven", text[s.CurrentStart..s.CurrentEnd]);
        Assert.Equal(" years ago", text[s.CurrentEnd..]);
    }

    [Fact]
    public void Punctuation_before_the_current_word_is_past()
    {
        var (text, tokens) = Line("continent, a new nation");
        var s = ReadingSpans.For(text.Length, tokens, 1); // "a"
        Assert.Equal("continent, ", text[..s.PastEnd]);
        Assert.Equal("a", text[s.CurrentStart..s.CurrentEnd]);
    }

    [Fact]
    public void Number_spoken_as_several_words_is_one_current_span()
    {
        var (text, tokens) = Line("the 25th of May");
        Assert.Equal("25th", text[ReadingSpans.For(text.Length, tokens, 1).CurrentStart..ReadingSpans.For(text.Length, tokens, 1).CurrentEnd]);
        Assert.Equal("25th", text[ReadingSpans.For(text.Length, tokens, 2).CurrentStart..ReadingSpans.For(text.Length, tokens, 2).CurrentEnd]);
    }

    [Fact]
    public void Line_already_read_is_all_past()
    {
        var (text, tokens) = Line("four score");
        var s = ReadingSpans.For(text.Length, tokens, 10);
        Assert.False(s.HasCurrent);
        Assert.Equal(text.Length, s.PastEnd);
    }

    [Fact]
    public void Without_word_marking_current_counts_as_past()
    {
        var (text, tokens) = Line("four score and seven");
        var s = ReadingSpans.For(text.Length, tokens, 1, markCurrent: false);
        Assert.False(s.HasCurrent);
        Assert.Equal("four score", text[..s.PastEnd]);
    }

    [Fact]
    public void Ctrl_h_cycles_all_styles()
    {
        var seen = new HashSet<HighlightStyle>();
        var style = HighlightStyle.WordAndLine;
        for (int i = 0; i < 4; i++) { seen.Add(style); style = ReadingSpans.Next(style); }
        Assert.Equal(4, seen.Count);
        Assert.Equal(HighlightStyle.WordAndLine, style);
    }
}
