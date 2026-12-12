using System.Globalization;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class RecentScriptsTests
{
    private static readonly DateTime T0 = new(2026, 12, 11, 15, 40, 0);

    private static RecentScript Entry(string path, int minutes = 0, bool pasted = false) =>
        new(path, Path.GetFileNameWithoutExtension(path), T0.AddMinutes(minutes), 100, pasted);

    [Fact]
    public void Touch_puts_newest_first_and_replaces_the_same_file()
    {
        var list = new RecentScriptList();
        list.Touch(Entry("/s/a.txt"));
        list.Touch(Entry("/s/b.txt"));
        list.Touch(Entry("/s/A.TXT", 5)); // same file, different case

        Assert.Equal(["/s/A.TXT", "/s/b.txt"], list.Items.Select(i => i.Path));
        Assert.Equal(T0.AddMinutes(5), list.Items[0].OpenedUtc);
    }

    [Fact]
    public void Touch_treats_relative_segments_as_the_same_file()
    {
        var list = new RecentScriptList();
        list.Touch(Entry("/s/x/../a.txt"));
        list.Touch(Entry("/s/a.txt"));
        Assert.Single(list.Items);
    }

    [Fact]
    public void Touch_returns_what_falls_off_the_end()
    {
        var list = new RecentScriptList(capacity: 2);
        Assert.Empty(list.Touch(Entry("/s/old.txt", pasted: true)));
        Assert.Empty(list.Touch(Entry("/s/b.txt")));
        var evicted = list.Touch(Entry("/s/c.txt"));

        Assert.Equal("/s/old.txt", Assert.Single(evicted).Path);
        Assert.True(evicted[0].Pasted);
        Assert.Equal(2, list.Items.Count);
    }

    [Fact]
    public void Loading_drops_blanks_duplicates_and_extras()
    {
        var list = new RecentScriptList([Entry("/s/a.txt"), Entry(""), Entry("/s/a.txt"), Entry("/s/b.txt"), Entry("/s/c.txt")], capacity: 2);
        Assert.Equal(["/s/a.txt", "/s/b.txt"], list.Items.Select(i => i.Path));
    }

    [Fact]
    public void Remove_and_prune()
    {
        var list = new RecentScriptList([Entry("/s/a.txt"), Entry("/s/b.txt"), Entry("/s/c.txt")]);
        Assert.Equal("/s/b.txt", list.Remove("/s/B.txt")?.Path);
        Assert.Null(list.Remove("/s/missing.txt"));

        var gone = list.Prune(p => p != "/s/c.txt");
        Assert.Equal("/s/c.txt", Assert.Single(gone).Path);
        Assert.Equal("/s/a.txt", Assert.Single(list.Items).Path);
    }

    [Theory]
    [InlineData("Good evening, everyone.\nWelcome.", "Good evening, everyone.")]
    [InlineData("\n\n   [Walk on]  \n(smile)\n  Good   evening  ", "Good evening")]
    [InlineData("   \n---\n", "Pasted script")]
    [InlineData("", "Pasted script")]
    public void Title_is_the_first_spoken_line(string text, string expected) =>
        Assert.Equal(expected, RecentScriptText.TitleOf(text));

    [Fact]
    public void Long_titles_are_cut_at_a_word()
    {
        string title = RecentScriptText.TitleOf("Thank you all for coming tonight to celebrate twenty-five years of the foundation's work", 40);
        Assert.Equal("Thank you all for coming tonight to…", title);
        Assert.True(title.Length <= 41);
    }

    [Theory]
    [InlineData(1, "1 word · under a minute")]
    [InlineData(150, "150 words · about 1 min")]
    [InlineData(214, "214 words · about 1½ min")]
    [InlineData(80, "80 words · under a minute")]
    [InlineData(2400, "2,400 words · about 16 min")]
    public void Length_estimates_reading_time(int words, string expected) =>
        Assert.Equal(expected, RecentScriptText.Length(words).Replace(' ', ' '));

    [Fact]
    public void When_reads_naturally()
    {
        var c = CultureInfo.InvariantCulture;
        Assert.Equal("just now", RecentScriptText.When(T0, T0.AddSeconds(30), c));
        Assert.Equal("just now", RecentScriptText.When(T0, T0.AddMinutes(-3), c)); // clock went back
        Assert.Equal("12 min ago", RecentScriptText.When(T0, T0.AddMinutes(12), c));
        Assert.Equal("today 15:40", RecentScriptText.When(T0, T0.AddHours(3), c));
        Assert.Equal("yesterday", RecentScriptText.When(T0, T0.AddHours(10), c)); // past midnight
        Assert.Equal("Friday", RecentScriptText.When(T0, T0.AddDays(4), c)); // the day it was opened
        Assert.Equal("11 Dec", RecentScriptText.When(T0, T0.AddDays(20), c));
        Assert.Equal("11 Dec 2026", RecentScriptText.When(T0, new DateTime(2027, 1, 2), c));
    }

    [Fact]
    public void Pasted_file_names_sort_by_time()
    {
        Assert.Equal("pasted-20261211-154000.txt", RecentScriptText.PastedFileName(T0));
    }
}

public class RecentScriptsSettingsTests
{
    [Fact]
    public void Entries_survive_a_round_trip_through_settings_json()
    {
        var entry = new RecentScript(@"C:\Scripts\gala.txt", "gala", new DateTime(2026, 12, 11, 15, 40, 0, DateTimeKind.Utc), 214, Pasted: true);
        string json = System.Text.Json.JsonSerializer.Serialize(new List<RecentScript> { entry });
        var back = System.Text.Json.JsonSerializer.Deserialize<List<RecentScript>>(json);
        Assert.Equal(entry, Assert.Single(back!));
    }

    [Fact]
    public void Older_entries_without_the_pasted_flag_still_load()
    {
        var back = System.Text.Json.JsonSerializer.Deserialize<List<RecentScript>>(
            """[{"Path":"C:\\a.txt","Title":"a","OpenedUtc":"2026-12-11T15:40:00Z","Words":3}]""");
        Assert.False(Assert.Single(back!).Pasted);
    }
}
