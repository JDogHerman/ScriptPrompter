using ScriptPrompter.Core.Evaluation;
using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class EvaluationTests
{
    private const string Script = """
        Good evening everyone and welcome to the annual Riverside Arts Gala.
        Tonight is about the people who keep the lights on and the curtains moving.
        Before we begin a few quick notes about the evening.
        Please silence your phones and look for anyone in a green lanyard.
        """;

    private static Fixture MakeFixture(Action<SyntheticFixtureBuilder> define)
    {
        var doc = ScriptParser.Parse(Script);
        var builder = new SyntheticFixtureBuilder(doc, seed: 3);
        define(builder);
        var dir = Path.Combine(Path.GetTempPath(), "sp-fixture-" + Guid.NewGuid().ToString("N"));
        var fixture = new Fixture { Name = "test", Words = builder.Words };
        fixture.Save(dir, Script);
        try
        {
            return Fixture.Load(dir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Fixture_round_trips_through_json()
    {
        var f = MakeFixture(b => b.ReadToEnd(0));
        Assert.Equal(ScriptParser.Parse(Script).Tokens.Count, f.Words.Count);
        Assert.All(f.Words, w => Assert.NotNull(w.ScriptIndex));
    }

    [Fact]
    public void TruthAt_tracks_the_last_finished_scripted_word()
    {
        var f = MakeFixture(b => b.Read(0, 4).AdLib("hello there").Read(5, 8));
        Assert.Equal(-1, f.TruthAt(0));
        Assert.Equal(4, f.TruthAt(f.Words.First(w => w.Text == "there").End));
        Assert.Equal(8, f.TruthAt(1000));
    }

    [Fact]
    public void Clean_read_with_a_perfect_recogniser_scores_lag_equal_to_latency()
    {
        var f = MakeFixture(b => b.ReadToEnd(0));
        var events = new FakeRecognizer(new FakeRecognizerOptions { Latency = 0.3 }).Generate(f);
        var score = Evaluator.Run(f, events);

        Assert.Equal(0.3, score.MedianLag, 2);
        Assert.Equal(0, score.MissedWords);
        Assert.Equal(0, score.MaxDriftLines);
        Assert.True(score.WithinOneLine > 0.95);
        Assert.Empty(new Thresholds().Check(score));
    }

    [Fact]
    public void Ad_lib_produces_a_resume_measurement_and_no_drift()
    {
        var f = MakeFixture(b => b.Read(0, b.LineEnd(0)).AdLib("what a wonderful crowd we have here").ReadToEnd(b.LineStart(1)));
        var score = Evaluator.Run(f, new FakeRecognizer().Generate(f));

        Assert.NotNull(score.WorstResume);
        Assert.Equal(0, score.MaxDriftLines);
    }

    [Fact]
    public void A_recogniser_that_hears_nothing_fails_the_gate()
    {
        var f = MakeFixture(b => b.ReadToEnd(0));
        var events = new FakeRecognizer(new FakeRecognizerOptions { DeletionRate = 1.0 }).Generate(f);
        var score = Evaluator.Run(f, events);

        Assert.Equal(f.Words.Count, score.MissedWords);
        Assert.NotEmpty(new Thresholds().Check(score));
    }

    [Fact]
    public void Fake_recogniser_is_deterministic_for_a_seed()
    {
        var f = MakeFixture(b => b.ReadToEnd(0));
        var options = new FakeRecognizerOptions { SubstitutionRate = 0.2, DeletionRate = 0.1, Seed = 7 };
        var a = new FakeRecognizer(options).Generate(f);
        var b = new FakeRecognizer(options).Generate(f);
        Assert.Equal(
            a.Select(e => string.Join(' ', e.Words.Select(w => w.Text))),
            b.Select(e => string.Join(' ', e.Words.Select(w => w.Text))));
    }

    [Fact]
    public void Percentile_interpolates()
    {
        Assert.Equal(2.5, Evaluator.Percentile([1, 2, 3, 4], 0.5));
        Assert.Equal(0, Evaluator.Percentile([], 0.5));
    }
}
