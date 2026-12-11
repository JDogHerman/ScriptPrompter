using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class TextNormalizerTests
{
    [Theory]
    [InlineData("Hello, World!", "hello world")]
    [InlineData("Don't stop", "dont stop")]
    [InlineData("It’s fine", "its fine")]
    [InlineData("well-known", "well known")]
    [InlineData("the 25th", "the twenty fifth")]
    [InlineData("1st 2nd 3rd 12th 40th 101st", "first second third twelfth fortieth one hundred first")]
    [InlineData("48,000 dollars", "forty eight thousand dollars")]
    [InlineData("about 20 minutes", "about twenty minutes")]
    [InlineData("at 9:30", "at nine thirty")]
    [InlineData("3.5 stars", "three point five stars")]
    [InlineData("50%", "fifty percent")]
    [InlineData("rock & roll", "rock and roll")]
    [InlineData("Café", "cafe")]
    public void Tokenize_normalises_text(string input, string expected)
    {
        Assert.Equal(expected, string.Join(' ', TextNormalizer.Tokenize(input)));
    }

    [Theory]
    [InlineData(0, "zero")]
    [InlineData(13, "thirteen")]
    [InlineData(101, "one hundred one")]
    [InlineData(1984, "one thousand nine hundred eighty four")]
    [InlineData(2_000_000, "two million")]
    public void NumberToWords_spells_numbers(long n, string expected)
    {
        Assert.Equal(expected, TextNormalizer.NumberToWords(n));
    }
}

public class ScriptParserTests
{
    [Fact]
    public void Stage_directions_and_speaker_labels_are_shown_but_not_tracked()
    {
        var doc = ScriptParser.Parse("""
            [Lights up]
            HOST: Good evening (smiles) everyone.

            Welcome.
            """);

        Assert.Equal(4, doc.Lines.Count);
        Assert.False(doc.Lines[0].IsSpoken);
        Assert.True(doc.Lines[1].IsSpoken);
        Assert.False(doc.Lines[2].IsSpoken);
        Assert.Equal(["good", "evening", "everyone", "welcome"], doc.Tokens.Select(t => t.Text));
        Assert.Equal([1, 1, 1, 3], doc.Tokens.Select(t => t.LineIndex));
    }

    [Fact]
    public void Tokens_map_back_to_their_characters_in_the_line()
    {
        var doc = ScriptParser.Parse("Say 20 words.");
        var twenty = doc.Tokens.Where(t => t.Text == "twenty").Single();
        Assert.Equal("20", doc.Lines[0].Text.Substring(twenty.CharStart, twenty.CharLength));
        Assert.Equal(["say", "twenty", "words"], doc.Tokens.Select(t => t.Text));
    }

    [Fact]
    public void LineOf_handles_start_and_end()
    {
        var doc = ScriptParser.Parse("[direction]\none two\nthree");
        Assert.Equal(1, doc.LineOf(-1));
        Assert.Equal(1, doc.LineOf(1));
        Assert.Equal(2, doc.LineOf(2));
        Assert.Equal(2, doc.LineOf(99));
    }
}
