using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Tests;

public class RehearsalTests
{
    // Four lines of five words: tokens 0-4, 5-9, 10-14, 15-19.
    private static readonly ScriptDocument Doc = ScriptParser.Parse(
        "one two three four five\n" +
        "six seven eight nine ten\n" +
        "alpha bravo charlie delta echo\n" +
        "red green blue black white");

    /// <summary>Reads tokens from..to at one word per <paramref name="secondsPerWord"/>, starting at time t.</summary>
    private static double Read(RehearsalRecorder r, int from, int to, double t, double secondsPerWord = 0.4)
    {
        for (int i = from; i <= to; i++)
        {
            t += secondsPerWord;
            r.OnPosition(i, TrackingState.Locked, t);
        }
        return t;
    }

    [Fact]
    public void Clean_read_reports_time_pace_and_no_findings()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 19, 0);
        var report = r.Build(t);

        Assert.Equal(20, report.WordsRead);
        Assert.True(report.ReachedEnd);
        Assert.Equal(8.0, report.TotalSeconds, 3);
        Assert.InRange(report.WordsPerMinute, 140, 160); // 20 words in ~7.6 s of reading
        Assert.Empty(report.SkippedLines);
        Assert.Empty(report.OffScript);
        Assert.Empty(report.PaceSections);
    }

    [Fact]
    public void Paused_time_is_not_counted()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 4, 0);
        r.Pause(t);
        r.Start(t + 100); // a long break
        t = Read(r, 5, 9, t + 100);
        var report = r.Build(t);
        Assert.Equal(4.0, report.TotalSeconds, 3);
    }

    [Fact]
    public void Jumping_over_a_line_reports_it_as_skipped()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 4, 0);
        t = Read(r, 10, 19, t); // line 1 never said
        var report = r.Build(t);

        Assert.Equal([1], report.SkippedLines);
        Assert.Equal(15, report.WordsRead);
        var items = RehearsalReportText.Items(report, Doc);
        Assert.Contains(items, i => i.LineIndex == 1 && i.Text.StartsWith("Skipped", StringComparison.Ordinal));
    }

    [Fact]
    public void A_recogniser_dropping_a_word_is_not_a_skip()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = 0;
        foreach (int p in new[] { 0, 1, 3, 4, 6, 7, 8, 9 })
        {
            t += 0.4;
            r.OnPosition(p, TrackingState.Locked, t);
        }
        var report = r.Build(t);
        Assert.Equal(10, report.WordsRead);
        Assert.Empty(report.SkippedLines);
    }

    [Fact]
    public void Manual_moves_do_not_count_words_as_read()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 4, 0);
        r.OnSeek(9, t); // clicked line 2
        t = Read(r, 10, 14, t);
        var report = r.Build(t);
        Assert.Equal([1], report.SkippedLines);
    }

    [Fact]
    public void Ad_libs_are_reported_with_their_place_and_length_and_not_counted_as_reading()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 6, 0);
        r.OnPosition(6, TrackingState.OffScript, t + 0.1);
        r.OnPosition(6, TrackingState.Locked, t + 5.1); // five seconds of chat
        t = Read(r, 7, 19, t + 5.1);
        var report = r.Build(t);

        var stretch = Assert.Single(report.OffScript);
        Assert.Equal(1, stretch.LineIndex);
        Assert.Equal(5.0, stretch.Duration, 3);
        Assert.False(stretch.Lost);
        // Reading time leaves out the ad-lib and the wait for the first word.
        Assert.Equal(report.TotalSeconds - 5.0 - 0.4, report.ReadingSeconds, 3);
    }

    [Fact]
    public void Short_off_script_blips_are_ignored()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 6, 0);
        r.OnPosition(6, TrackingState.OffScript, t + 0.1);
        r.OnPosition(6, TrackingState.Locked, t + 0.6);
        var report = r.Build(t + 1);
        Assert.Empty(report.OffScript);
    }

    [Fact]
    public void Lost_stretches_are_marked_as_lost()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 4, 0);
        r.OnPosition(4, TrackingState.OffScript, t);
        r.OnPosition(4, TrackingState.Searching, t + 2);
        r.OnPosition(5, TrackingState.Locked, t + 4);
        var stretch = Assert.Single(r.Build(t + 4).OffScript);
        Assert.True(stretch.Lost);
        Assert.Equal(4.0, stretch.Duration, 3);
    }

    [Fact]
    public void A_line_read_much_slower_than_the_rest_is_flagged()
    {
        var r = new RehearsalRecorder(Doc);
        r.Start(0);
        double t = Read(r, 0, 4, 0, 0.4);
        t = Read(r, 5, 9, t, 0.4);
        t = Read(r, 10, 14, t, 1.2); // dragging
        t = Read(r, 15, 19, t, 0.4);
        var report = r.Build(t);

        var section = Assert.Single(report.PaceSections);
        Assert.True(section.Slower);
        Assert.Equal(2, section.FirstLine);
    }

    [Fact]
    public void Report_text_names_lines_by_spoken_line_number()
    {
        var doc = ScriptParser.Parse("[Walk on]\n\none two three four five\nsix seven eight nine ten\nlast words here now please");
        var r = new RehearsalRecorder(doc);
        r.Start(0);
        double t = Read(r, 0, 4, 0);
        t = Read(r, 10, 14, t);
        var text = RehearsalReportText.ToText(r.Build(t), doc, "talk.txt", new DateTime(2026, 1, 2, 3, 4, 0));
        Assert.Contains("Line 2: Skipped: \"six seven eight nine ten\"", text);
        Assert.Contains("Rehearsal report: talk.txt", text);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65, "1:05")]
    [InlineData(3723, "1:02:03")]
    public void Durations_read_like_a_clock(double seconds, string expected) =>
        Assert.Equal(expected, RehearsalReportText.Duration(seconds));
}
