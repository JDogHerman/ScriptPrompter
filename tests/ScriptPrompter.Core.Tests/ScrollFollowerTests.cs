using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Tests;

public class ScrollFollowerTests
{
    [Fact]
    public void Stays_still_when_target_does_not_move()
    {
        var f = new ScrollFollower();
        f.Reset(100);
        for (int i = 0; i < 120; i++) f.Step(100, 1 / 60.0);
        Assert.Equal(100, f.Offset);
        Assert.Equal(0, f.Velocity);
    }

    [Fact]
    public void Reaches_a_small_move_quickly_without_overshoot()
    {
        var f = new ScrollFollower();
        double max = 0;
        int frames = 0;
        while (f.Offset < 57 && frames < 600) // 95 % of the way
        {
            f.Step(60, 1 / 60.0);
            max = Math.Max(max, f.Offset);
            frames++;
        }
        Assert.True(frames / 60.0 < 0.6, $"took {frames / 60.0:F2}s");
        Assert.True(max <= 60);
    }

    [Fact]
    public void Motion_is_continuous_when_target_advances_word_by_word()
    {
        // Target steps 20 px every 0.4 s (2.5 words a second); the view should never stop between words.
        var f = new ScrollFollower();
        double target = 0, last = 0;
        int stalls = 0;
        for (int frame = 1; frame < 60 * 4; frame++) // ends just before the next word
        {
            if (frame % 24 == 0) target += 20;
            f.Step(target, 1 / 60.0);
            if (frame > 30 && f.Offset - last < 0.01 && f.Offset < target - 1) stalls++;
            last = f.Offset;
        }
        Assert.Equal(0, stalls);
        Assert.True(target - f.Offset < 20, "should trail by less than one word");
    }

    [Fact]
    public void Long_jump_is_faster()
    {
        var slow = new ScrollFollower();
        var fast = new ScrollFollower();
        slow.Step(2000, 0.1);
        fast.Step(2000, 0.1, jumpDistance: 500);
        Assert.True(fast.Offset > slow.Offset);
    }

    [Theory]
    [InlineData(0, 0.0)]     // nothing said: line on the marker
    [InlineData(1, 0.15)]    // first word plus 1.5 words of lead, of 10
    [InlineData(5, 0.55)]
    [InlineData(10, 1.0)]    // clamped: next line on the marker
    public void Line_target_moves_toward_next_line_as_words_are_said(int said, double expected) =>
        Assert.Equal(100 + 50 * expected, ScrollFollower.LineTarget(100, 150, said, 10, 1.5), 6);
}
