using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class WordSimilarityTests
{
    [Theory]
    [InlineData("theatre", "theater")]
    [InlineData("lanyard", "lanyerd")]
    [InlineData("riverside", "riversid")]
    [InlineData("the", "the")]
    public void Near_misses_match(string a, string b) => Assert.True(WordSimilarity.IsMatch(a, b));

    [Theory]
    [InlineData("the", "a")]
    [InlineData("stage", "screen")]
    [InlineData("in", "on")]
    public void Different_words_do_not_match(string a, string b) => Assert.False(WordSimilarity.IsMatch(a, b));

    [Fact]
    public void Soundex_matches_reference_values()
    {
        Assert.Equal("R163", WordSimilarity.Soundex("robert"));
        Assert.Equal("R163", WordSimilarity.Soundex("rupert"));
        Assert.Equal("A261", WordSimilarity.Soundex("ashcraft"));
    }
}

public class WordAlignerTests
{
    private const string Script = """
        Good evening everyone and welcome to the annual Riverside Arts Gala.
        Tonight is about the people who keep the lights on and the curtains moving.
        Before we begin a few quick notes about the evening.
        Please silence your phones and look for anyone in a green lanyard.
        Dinner will be served shortly and the auction closes later tonight.
        """;

    private static readonly ScriptDocument Doc = ScriptParser.Parse(Script);

    private static WordAligner Feed(string spoken, WordAligner? aligner = null)
    {
        aligner ??= new WordAligner(Doc);
        foreach (var w in TextNormalizer.Tokenize(spoken)) aligner.Accept(w);
        return aligner;
    }

    private static int IndexOf(string word, int nth = 1) =>
        Doc.Tokens.Where(t => t.Text == word).Skip(nth - 1).First().Index;

    [Fact]
    public void Follows_a_clean_read_word_by_word()
    {
        var a = Feed("good evening everyone and welcome");
        Assert.Equal(IndexOf("welcome"), a.Position);
        Assert.Equal(TrackingState.Locked, a.State);
    }

    [Fact]
    public void Waits_until_the_first_script_word()
    {
        var a = Feed("okay um testing testing");
        Assert.Equal(-1, a.Position);
        Assert.Equal(TrackingState.Waiting, a.State);
    }

    [Fact]
    public void Holds_position_during_an_ad_lib()
    {
        var a = Feed("good evening everyone and welcome to the annual riverside arts gala");
        int before = a.Position;
        Feed("and I have to say it is so good to see you", a);
        Assert.Equal(before, a.Position);
        Assert.Equal(TrackingState.OffScript, a.State);
    }

    [Fact]
    public void Resumes_where_the_speaker_left_off_after_an_ad_lib()
    {
        var a = Feed("good evening everyone and welcome to the annual riverside arts gala");
        Feed("what a crowd we have", a);
        Feed("tonight is about", a);
        Assert.Equal(IndexOf("about"), a.Position);
        Assert.Equal(TrackingState.Locked, a.State);
    }

    [Fact]
    public void Tolerates_a_misheard_word()
    {
        var a = Feed("good evening everyone and welcome to the annual riversyde arts gala");
        Assert.Equal(IndexOf("gala"), a.Position);
    }

    [Fact]
    public void Tolerates_a_dropped_word()
    {
        var a = Feed("good evening everyone welcome to the");
        Assert.Equal(IndexOf("the"), a.Position);
    }

    [Fact]
    public void Handles_words_the_recogniser_merged()
    {
        var a = Feed("good evening everyone and welcome to the annual riversidearts gala");
        Assert.Equal(IndexOf("gala"), a.Position);
        Feed("tonight is about the people who keep the lights onand the curtains", a);
        Assert.Equal(IndexOf("curtains"), a.Position);
    }

    [Fact]
    public void Handles_a_word_the_recogniser_split()
    {
        var a = Feed("good evening every one and welcome");
        Assert.Equal(IndexOf("welcome"), a.Position);
    }

    [Fact]
    public void Follows_a_skip_forward_of_a_line()
    {
        var a = Feed("good evening everyone and welcome to the annual riverside arts gala");
        Feed("before we begin a few quick notes", a);
        Assert.Equal(IndexOf("notes"), a.Position);
    }

    [Fact]
    public void Follows_a_jump_back_to_repeat_a_line()
    {
        var a = Feed("""
            good evening everyone and welcome to the annual riverside arts gala
            tonight is about the people who keep the lights on and the curtains moving
            """);
        Feed("sorry let me try that again", a);
        Feed("tonight is about the people", a);
        Assert.Equal(IndexOf("people"), a.Position);
    }

    [Fact]
    public void Common_words_in_an_ad_lib_do_not_cause_a_jump()
    {
        var a = Feed("good evening everyone and welcome to the annual riverside arts gala");
        int before = a.Position;
        Feed("and the and the in a", a);
        Assert.Equal(before, a.Position);
    }

    [Fact]
    public void Resumes_after_a_pause_when_the_first_words_were_not_heard()
    {
        var a = new WordAligner(Doc);
        double t = 0;
        foreach (var w in TextNormalizer.Tokenize("good evening everyone and welcome to the annual riverside arts gala"))
        {
            a.Accept(w, t);
            t += 0.3;
        }
        t += 6; // applause
        // "tonight is about" were lost by the recogniser.
        foreach (var w in TextNormalizer.Tokenize("the people"))
        {
            a.Accept(w, t);
            t += 0.3;
        }
        Assert.Equal(IndexOf("people"), a.Position);
    }

    [Fact]
    public void Without_a_pause_the_same_words_need_more_evidence()
    {
        var a = Feed("good evening everyone and welcome to the annual riverside arts gala");
        Feed("the people", a);
        Assert.Equal(IndexOf("gala"), a.Position);
    }

    [Fact]
    public void Silence_never_moves_the_pointer()
    {
        var a = Feed("good evening everyone");
        int before = a.Position;
        Assert.False(a.Accept(""));
        Assert.Equal(before, a.Position);
    }

    [Fact]
    public void Manual_reset_moves_the_pointer_and_tracking_continues_from_there()
    {
        var a = new WordAligner(Doc);
        a.Reset(IndexOf("please") - 1);
        Feed("please silence your phones", a);
        Assert.Equal(IndexOf("phones"), a.Position);
    }
}

public class StreamingAlignerTests
{
    private static readonly ScriptDocument Doc = ScriptParser.Parse("one two three four five six seven eight nine ten");

    private static RecognitionEvent Event(double time, bool final, params string[] words) =>
        new(time, words.Select((w, i) => new RecognizedWord(w, i * 0.3, i * 0.3 + 0.25)).ToList(), final);

    [Fact]
    public void Partials_move_the_pointer_before_the_final()
    {
        var s = new StreamingAligner(Doc);
        var u = s.Process(Event(0.5, false, "one", "two"));
        Assert.Equal(1, u.Position);
        Assert.True(u.IsTentative);

        u = s.Process(Event(1.0, true, "one", "two", "three"));
        Assert.Equal(2, u.Position);
        Assert.False(u.IsTentative);
    }

    [Fact]
    public void A_revised_partial_does_not_pull_the_pointer_back()
    {
        var s = new StreamingAligner(Doc);
        s.Process(Event(0.5, false, "one", "two", "three"));
        var u = s.Process(Event(0.7, false, "one", "two", "tree"));
        Assert.Equal(2, u.Position);
    }
}

public class PartialPrefixTests
{
    private static ScriptPrompter.Core.Recognition.RecognitionEvent Partial(params string[] words) =>
        new(0, words.Select((w, i) => new ScriptPrompter.Core.Recognition.RecognizedWord(w, i * 0.3, i * 0.3 + 0.2)).ToList(), IsFinal: false);

    [Fact]
    public void Partly_heard_next_word_moves_the_view_early()
    {
        var doc = ScriptPrompter.Core.Script.ScriptParser.Parse("The kitchen with the yellow curtains.");
        var a = new ScriptPrompter.Core.Alignment.StreamingAligner(doc);
        Assert.Equal(0, a.Process(Partial("the")).Position);
        Assert.Equal(1, a.Process(Partial("the", "kitch")).Position);
    }

    [Fact]
    public void Short_or_unrelated_fragments_do_not_move_it()
    {
        var doc = ScriptPrompter.Core.Script.ScriptParser.Parse("The kitchen with the yellow curtains.");
        var a = new ScriptPrompter.Core.Alignment.StreamingAligner(doc);
        a.Process(Partial("the"));
        Assert.Equal(0, a.Process(Partial("the", "ki")).Position);
        Assert.Equal(0, a.Process(Partial("the", "bath")).Position);
    }
}
