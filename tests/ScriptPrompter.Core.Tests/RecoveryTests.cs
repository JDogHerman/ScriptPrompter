using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Tests;

public class RecoveryTests
{
    private static readonly ScriptDocument Doc = ScriptParser.Parse(
        "Good evening and welcome to the annual gala\n" +              // line 0, tokens 0-7
        "Tonight we celebrate a year of remarkable work\n" +            // line 1, tokens 8-15
        "Our volunteers planted four thousand trees\n" +                // line 2
        "And our donors funded three new classrooms\n" +                // line 3
        "Please join me in thanking everyone here tonight");            // line 4

    private static RecognitionEvent Heard(string text, bool final = true) =>
        new(0, TextNormalizer.Tokenize(text).Select(w => new RecognizedWord(w, 0, 0)).ToList(), final);

    [Fact]
    public void Offers_the_place_where_the_words_just_heard_match_first()
    {
        var helper = new RecoveryHelper(Doc);
        helper.OnHeard(Heard("um so our donors funded"));
        var candidates = helper.Candidates(lastSure: 9);

        var best = candidates[0];
        Assert.Equal(3, best.LineIndex);
        Assert.Equal(RecoveryReason.Heard, best.Reason);
        Assert.Equal("funded", Doc.Tokens[best.Position].Text);
        Assert.True(best.Score >= 3);
    }

    [Fact]
    public void Always_offers_the_line_after_the_last_sure_place()
    {
        var helper = new RecoveryHelper(Doc);
        helper.OnHeard(Heard("our donors funded"));
        var candidates = helper.Candidates(lastSure: 15); // end of line 1
        Assert.Contains(candidates, c => c.LineIndex == 2 && c.Reason == RecoveryReason.NextLine && c.Position == 15);
    }

    [Fact]
    public void Mid_line_the_next_place_carries_on_from_the_last_sure_word()
    {
        var helper = new RecoveryHelper(Doc);
        var next = Assert.Single(helper.Candidates(lastSure: 10));
        Assert.Equal(1, next.LineIndex);
        Assert.Equal(10, next.Position);
    }

    [Fact]
    public void Chatter_that_is_not_in_the_script_offers_only_the_next_line()
    {
        var helper = new RecoveryHelper(Doc);
        helper.OnHeard(Heard("sorry about that the microphone fell over"));
        var c = Assert.Single(helper.Candidates(lastSure: 7));
        Assert.Equal(RecoveryReason.NextLine, c.Reason);
    }

    [Fact]
    public void Offers_at_most_three_places_on_different_lines()
    {
        var doc = ScriptParser.Parse(string.Join('\n', Enumerable.Repeat("we will rise again together", 6)));
        var helper = new RecoveryHelper(doc);
        helper.OnHeard(Heard("rise again together"));
        var candidates = helper.Candidates(lastSure: 12);
        Assert.Equal(3, candidates.Count);
        Assert.Equal(candidates.Count, candidates.Select(c => c.LineIndex).Distinct().Count());
        Assert.Equal(2, candidates[0].LineIndex); // the repeat nearest the last sure place wins the tie
    }

    [Fact]
    public void Partials_replace_each_other_and_clear_forgets()
    {
        var helper = new RecoveryHelper(Doc);
        helper.OnHeard(Heard("please join", final: false));
        helper.OnHeard(Heard("please join me", final: false));
        Assert.Equal(["please", "join", "me"], helper.Recent());
        helper.Clear();
        Assert.Empty(helper.Recent());
    }
}
