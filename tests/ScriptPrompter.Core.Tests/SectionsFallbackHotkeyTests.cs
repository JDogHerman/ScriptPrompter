using ScriptPrompter.Core.Input;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Tests;

public class SectionJumpTests
{
    // Lines: 0 [INTRO], 1 one two, 2 three four, 3 blank, 4 [pause], 5 [Part two], 6 five six, 7 [Close], 8 seven eight
    private static readonly ScriptDocument Doc = ScriptParser.Parse(
        "[INTRO]\none two\nthree four\n\n[pause]\n[Part two]\nfive six\n[Close]\nseven eight");

    private static readonly IReadOnlyList<ScriptSection> Sections = ScriptNavigator.Sections(Doc);

    [Fact]
    public void Cue_lines_are_not_sections()
    {
        Assert.Equal(["INTRO", "Part two", "Close"], Sections.Select(s => s.Title));
    }

    [Fact]
    public void Current_section_follows_the_line_being_read()
    {
        Assert.Equal(0, ScriptNavigator.CurrentSection(Doc, Sections, -1));
        Assert.Equal(0, ScriptNavigator.CurrentSection(Doc, Sections, 2));  // "three"
        Assert.Equal(1, ScriptNavigator.CurrentSection(Doc, Sections, 3));  // "four" said: reading "five six" next
        Assert.Equal(2, ScriptNavigator.CurrentSection(Doc, Sections, 7));
    }

    [Fact]
    public void Script_before_the_first_heading_is_in_no_section()
    {
        var doc = ScriptParser.Parse("hello there\n[Part one]\none two");
        var sections = ScriptNavigator.Sections(doc);
        Assert.Equal(-1, ScriptNavigator.CurrentSection(doc, sections, 0));
        Assert.Equal(1, ScriptNavigator.MoveSections(doc, sections, 0, 1)); // to before "one"
    }

    [Fact]
    public void Next_section_goes_forward_and_stays_put_in_the_last()
    {
        Assert.Equal(3, ScriptNavigator.MoveSections(Doc, Sections, 0, 1));   // before "five"
        Assert.Equal(5, ScriptNavigator.MoveSections(Doc, Sections, 3, 1));   // before "seven"
        Assert.Equal(6, ScriptNavigator.MoveSections(Doc, Sections, 6, 1));   // last section: no move
    }

    [Fact]
    public void Previous_section_goes_to_the_start_of_this_one_first()
    {
        Assert.Equal(3, ScriptNavigator.MoveSections(Doc, Sections, 4, -1));  // part way into "Part two": its start
        Assert.Equal(-1, ScriptNavigator.MoveSections(Doc, Sections, 3, -1)); // at its start: back to INTRO
        Assert.Equal(-1, ScriptNavigator.MoveSections(Doc, Sections, -1, -1)); // first section: stays
    }

    [Fact]
    public void No_sections_means_no_move()
    {
        var doc = ScriptParser.Parse("one two");
        Assert.Equal(0, ScriptNavigator.MoveSections(doc, [], 0, 1));
    }
}

public class AutoScrollFallbackTests
{
    private const int LastToken = 999;

    /// <summary>Runs the fallback for <paramref name="seconds"/> at 10 ticks a second, feeding audio of the given peak.</summary>
    private static (double Time, int Position) Run(AutoScrollFallback f, double time, int position, double seconds, float? peak, double wpm = 120)
    {
        for (int i = 0; i < seconds * 10; i++)
        {
            time += 0.1;
            if (peak is float p) f.Audio(time, p);
            if (f.Tick(time, position, LastToken, wpm) is int next) position = next;
        }
        return (time, position);
    }

    private static AutoScrollFallback Reading(FallbackMode mode, out double time)
    {
        var f = new AutoScrollFallback { Mode = mode };
        time = 0;
        f.Start(time);
        f.Audio(0.5, 0.2f);
        f.Matched(0.5);
        time = 0.5;
        return f;
    }

    [Fact]
    public void Off_never_moves_even_when_the_mic_dies()
    {
        var f = Reading(FallbackMode.Off, out double t);
        f.MicFailed();
        var (_, position) = Run(f, t, 10, 10, peak: null);
        Assert.Equal(10, position);
        Assert.False(f.IsActive);
    }

    [Fact]
    public void A_pause_with_a_working_mic_does_not_move_in_dropout_mode()
    {
        var f = Reading(FallbackMode.MicDropout, out double t);
        var (_, position) = Run(f, t, 10, 20, peak: 0.01f); // room hiss, no words
        Assert.Equal(10, position);
    }

    [Fact]
    public void Mic_silence_scrolls_at_the_measured_pace_after_the_delay()
    {
        var f = Reading(FallbackMode.MicDropout, out double t);
        var (t2, position) = Run(f, t, 10, 2.0, peak: 0f); // within the delay
        Assert.Equal(10, position);
        (_, position) = Run(f, t2, position, 10, peak: 0f, wpm: 120); // 2 words a second
        Assert.True(f.IsActive);
        Assert.Equal(FallbackReason.MicDropout, f.Reason);
        Assert.InRange(position, 10 + 18, 10 + 21);
    }

    [Fact]
    public void A_failed_or_silent_device_counts_and_sound_coming_back_hands_over()
    {
        var f = Reading(FallbackMode.MicDropout, out double t);
        f.MicFailed();
        var (t2, position) = Run(f, t, 10, 3, peak: null);
        Assert.True(position > 10);
        Assert.True(f.IsActive);

        (_, int after) = Run(f, t2, position, 3, peak: 0.2f); // a new mic delivers sound
        Assert.False(f.IsActive);
        Assert.Equal(position, after);
    }

    [Fact]
    public void Never_starts_before_the_speaker_has_read_since_starting_or_jumping()
    {
        var f = new AutoScrollFallback { Mode = FallbackMode.MicDropout };
        f.Start(0);
        var (t, position) = Run(f, 0, -1, 5, peak: 0f);
        Assert.Equal(-1, position);

        f.Matched(t);
        f.Seek(t); // a click on another line
        (_, position) = Run(f, t, 40, 5, peak: 0f);
        Assert.Equal(40, position);
    }

    [Fact]
    public void Quiet_mode_scrolls_when_nothing_is_heard_and_stops_on_speech()
    {
        var f = Reading(FallbackMode.NoSpeech, out double t);
        f.NoSpeechSeconds = 4;
        var (t2, position) = Run(f, t, 10, 3.5, peak: 0.01f);
        Assert.Equal(10, position);
        (t2, position) = Run(f, t2, position, 3, peak: 0.01f);
        Assert.Equal(FallbackReason.NoSpeech, f.Reason);
        Assert.True(position > 10);

        f.Heard(t2); // any words, even an ad-lib
        Assert.False(f.IsActive);
        (_, int after) = Run(f, t2, position, 1, peak: 0.01f);
        Assert.Equal(position, after);
    }

    [Fact]
    public void Pace_is_clamped_and_it_stops_at_the_end()
    {
        var f = Reading(FallbackMode.MicDropout, out double t);
        var (t2, position) = Run(f, t, 10, 2.5, peak: 0f, wpm: 2000);
        (_, int after) = Run(f, t2, position, 6, peak: 0f, wpm: 2000); // clamped to 220 wpm: about 22 words
        Assert.InRange(after - position, 18, 23);

        var g = Reading(FallbackMode.MicDropout, out double u);
        var (_, end) = Run(g, u, LastToken - 2, 10, peak: 0f);
        Assert.Equal(LastToken, end);
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("F13", "F13")]
    [InlineData("ctrl + shift + f13", "Ctrl+Shift+F13")]
    [InlineData("Shift+Control+P", "Ctrl+Shift+P")]
    [InlineData("win+alt+pagedown", "Alt+Win+Pagedown")]
    [InlineData("MediaPlayPause", "MediaPlayPause")]
    public void Hotkeys_parse_and_print_in_a_fixed_order(string text, string expected)
    {
        Assert.True(Hotkey.TryParse(text, out var key));
        Assert.Equal(expected, key.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+")]
    [InlineData("A+B")]
    [InlineData("F13+Ctrl")]
    [InlineData("Ctrl+Page Down")]
    public void Bad_hotkeys_are_refused(string text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void Keys_compare_without_case()
    {
        Assert.True(Hotkey.TryParse("ctrl+pagedown", out var a));
        Assert.Equal(new Hotkey(HotkeyModifiers.Ctrl, "PageDown"), a);
        Assert.Equal(new Hotkey(HotkeyModifiers.Ctrl, "PageDown").GetHashCode(), a.GetHashCode());
    }

    [Fact]
    public void Defaults_are_the_media_keys()
    {
        var map = new HotkeyMap();
        Assert.Equal(PrompterAction.StartPause, map.Find(new Hotkey(HotkeyModifiers.None, "MediaPlayPause")));
        Assert.Equal(PrompterAction.NextSection, map.Find(new Hotkey(HotkeyModifiers.None, "MediaNextTrack")));
        Assert.Null(map.Find(new Hotkey(HotkeyModifiers.None, "F13")));
    }

    [Fact]
    public void A_key_does_one_action_and_moves_when_bound_again()
    {
        var map = new HotkeyMap([]);
        var f13 = new Hotkey(HotkeyModifiers.None, "F13");
        Assert.Null(map.Bind(PrompterAction.StartPause, f13));
        map.Bind(PrompterAction.StartPause, new Hotkey(HotkeyModifiers.None, "B"));
        Assert.Equal(PrompterAction.StartPause, map.Bind(PrompterAction.NextLine, f13));
        Assert.Equal(PrompterAction.NextLine, map.Find(f13));
        Assert.Equal(["B"], map.KeysFor(PrompterAction.StartPause).Select(k => k.ToString()));

        map.Clear(PrompterAction.NextLine);
        Assert.Null(map.Find(f13));
    }

    [Fact]
    public void Saved_bindings_round_trip_and_bad_ones_are_dropped()
    {
        var map = new HotkeyMap([
            new HotkeyBinding(PrompterAction.NextSection, "Ctrl+F14"),
            new HotkeyBinding(PrompterAction.PreviousSection, "not a key"),
            new HotkeyBinding((PrompterAction)99, "F15"),
        ]);
        var saved = map.ToBindings();
        Assert.Equal([new HotkeyBinding(PrompterAction.NextSection, "Ctrl+F14")], saved);
        Assert.Equal(PrompterAction.NextSection, new HotkeyMap(saved).Find(new Hotkey(HotkeyModifiers.Ctrl, "F14")));
        Assert.Empty(new HotkeyMap([]).All);
    }
}
