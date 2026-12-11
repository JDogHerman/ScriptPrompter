using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Tests;

public class PaceTests
{
    /// <summary>Reads words at <paramref name="wpm"/> from the current place for <paramref name="seconds"/>.</summary>
    private static (double Time, int Position) Read(PaceEstimator p, double wpm, double seconds, double t = 0, int position = -1)
    {
        double step = 60 / wpm;
        for (double end = t + seconds; t + step <= end + 1e-9;)
        {
            t += step;
            position++;
            p.Add(t, position);
        }
        return (t, position);
    }

    [Fact]
    public void Before_measuring_it_uses_the_default_pace_and_gives_no_nudge()
    {
        var p = new PaceEstimator(300);
        var cue = p.Cue(-1, 0, targetSeconds: 60);
        Assert.False(cue.Measured);
        Assert.Equal(120, cue.SecondsLeft, 3); // 300 words at 150 wpm
        Assert.Equal(TimeCueLevel.None, cue.Level);
        Assert.StartsWith("about 150 wpm", PaceEstimator.Describe(cue), StringComparison.Ordinal);
    }

    [Fact]
    public void Measures_the_speakers_own_pace_and_time_left()
    {
        var p = new PaceEstimator(300);
        var (t, pos) = Read(p, 120, 20);
        var cue = p.Cue(pos, t, null);
        Assert.True(cue.Measured);
        Assert.InRange(cue.WordsPerMinute, 115, 125);
        Assert.InRange(cue.SecondsLeft, 125, 135); // 260 words left at 120 wpm = 130 s
    }

    [Fact]
    public void Pace_follows_recent_reading_not_the_whole_run()
    {
        var p = new PaceEstimator(1000) { WindowSeconds = 20 };
        var (t, pos) = Read(p, 100, 60);
        (t, pos) = Read(p, 180, 30, t, pos);
        Assert.InRange(p.MeasuredWordsPerMinute!.Value, 170, 190);
    }

    [Fact]
    public void Skips_are_not_counted_as_fast_reading()
    {
        var p = new PaceEstimator(1000);
        var (t, pos) = Read(p, 120, 10);
        p.Add(t + 0.5, pos + 200); // jumped ahead a page
        (t, pos) = Read(p, 120, 10, t + 0.5, pos + 200);
        Assert.InRange(p.MeasuredWordsPerMinute!.Value, 110, 125);
    }

    [Fact]
    public void Nudges_when_the_projected_finish_runs_over_the_target()
    {
        var p = new PaceEstimator(300);
        var (t, pos) = Read(p, 100, 30); // slow: 300 words would take 3 minutes
        var cue = p.Cue(pos, t, targetSeconds: 120);
        Assert.Equal(TimeCueLevel.RunningLong, cue.Level);
        Assert.InRange(cue.OffBySeconds, 55, 65);
        Assert.Contains("over target", PaceEstimator.Describe(cue), StringComparison.Ordinal);
    }

    [Fact]
    public void On_time_within_the_tolerance()
    {
        var p = new PaceEstimator(300);
        var (t, pos) = Read(p, 150, 30);
        Assert.Equal(TimeCueLevel.OnTime, p.Cue(pos, t, targetSeconds: 125).Level);
        Assert.Equal(TimeCueLevel.RunningShort, p.Cue(pos, t, targetSeconds: 200).Level);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("5", 300.0)]
    [InlineData("4:30", 270.0)]
    [InlineData("1:02:00", 3720.0)]
    [InlineData("90s", 90.0)]
    [InlineData("2.5m", 150.0)]
    [InlineData("3 min", 180.0)]
    public void Target_lengths_parse(string text, double? expected)
    {
        Assert.True(PaceEstimator.TryParseDuration(text, out var seconds));
        Assert.Equal(expected, seconds);
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("1:xx")]
    [InlineData("-3")]
    public void Nonsense_targets_are_rejected(string text) => Assert.False(PaceEstimator.TryParseDuration(text, out _));
}
