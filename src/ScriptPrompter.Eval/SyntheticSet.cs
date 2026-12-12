using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Eval;

/// <summary>
/// The built-in synthetic fixtures: each test-strategy category on each sample script.
/// Regenerate with <c>scriptprompter-eval synth</c> after changing a script or a definition.
/// </summary>
internal sealed record SyntheticCase(Fixture Fixture, string ScriptText, IReadOnlyList<SpeechSegment> Segments, double WordsPerMinute);

internal static class SyntheticSet
{
    public static IEnumerable<SyntheticCase> Build(string scriptsDir)
    {
        var gala = File.ReadAllText(Path.Combine(scriptsDir, "gala-welcome.txt"));
        var song = File.ReadAllText(Path.Combine(scriptsDir, "song-chorus.txt"));
        var mono = File.ReadAllText(Path.Combine(scriptsDir, "monologue.txt"));
        var hosts = File.ReadAllText(Path.Combine(scriptsDir, "two-hosts.txt"));
        var notes = File.ReadAllText(Path.Combine(scriptsDir, "stage-notes.txt"));

        yield return Make("gala-clean", "Gala welcome read word for word.", ["clean"], gala, b => b.ReadToEnd(0));

        yield return Make("gala-adlib", "Two ad-libs, then back on script where the speaker left off.", ["adlib"], gala, b =>
        {
            b.Read(0, b.LineEnd(3))
             .AdLib("and I have to say it is wonderful to see so many familiar faces here tonight")
             .Read(b.LineStart(4), b.LineEnd(7))
             .AdLib("give yourselves a round of applause for that")
             .ReadToEnd(b.LineStart(8));
        });

        yield return Make("gala-pause", "Pauses of 4 and 8 seconds for applause.", ["pause"], gala, b =>
        {
            b.Read(0, b.LineEnd(2)).Pause(4).Read(b.LineStart(3), b.LineEnd(8)).Pause(8).ReadToEnd(b.LineStart(10));
        });

        yield return Make("gala-skip", "Skips the housekeeping notes (two lines).", ["skip"], gala, b =>
        {
            b.Read(0, b.LineEnd(4)).ReadToEnd(b.LineStart(7));
        });

        yield return Make("gala-jumpback", "Repeats the fundraising line after a stumble.", ["jump-back"], gala, b =>
        {
            b.Read(0, b.LineEnd(8)).AdLib("sorry let me say that again").ReadToEnd(b.LineStart(7));
        });

        yield return Make("gala-long-adlib", "A 40-word story in the middle, then back where the speaker left off.", ["adlib"], gala, b =>
        {
            b.Read(0, b.LineEnd(5))
             .AdLib("and actually that reminds me of last year when the fire alarm went off right in the middle of dinner "
                 + "and we all ended up standing in the car park in the rain with our desserts so please do not touch anything red tonight")
             .ReadToEnd(b.LineStart(6));
        });

        yield return Make("gala-big-skip", "Skips four lines of notes and the fundraising total.", ["skip"], gala, b =>
        {
            b.Read(0, b.LineEnd(4)).ReadToEnd(b.LineStart(10));
        });

        // Two hosts sharing one microphone: the labels are not said, and tracking carries on through
        // every handover because it follows the words, not a voice.
        yield return Make("hosts-clean", "Two hosts take turns on one mic, word for word.", ["clean", "speakers"], hosts, b => b.ReadToEnd(0));

        yield return Make("hosts-handover", "Two hosts; a pause and a quick thank-you at each of two handovers.", ["speakers", "pause", "adlib"], hosts, b =>
        {
            b.Read(0, b.LineEnd(2))
             .Pause(2)
             .Read(b.LineStart(3), b.LineEnd(8))
             .AdLib("thanks Sam")
             .Read(b.LineStart(9), b.LineEnd(10))
             .Pause(3)
             .ReadToEnd(b.LineStart(12));
        });

        yield return Make("song-clean", "Song with a repeated chorus, sung through.", ["clean", "repetition"], song, b => b.ReadToEnd(0));

        yield return Make("song-extra-chorus", "Singer adds an extra chorus at the end.", ["repetition", "jump-back"], song, b =>
        {
            int chorusStart = b.LineStart(15);
            b.ReadToEnd(0).Pause(1.5).Read(chorusStart, b.LineEnd(16));
        });

        yield return Make("mono-clean", "Monologue at a normal pace.", ["clean"], mono, b => b.ReadToEnd(0));

        yield return Make("mono-restart", "Gets six lines in, then starts again from the top.", ["jump-back"], mono, b =>
        {
            b.Read(0, b.LineEnd(6)).AdLib("no let me start that again from the top").Pause(1.5).ReadToEnd(0);
        });

        yield return Make("mono-fast-adlib", "Fast delivery (190 wpm) with a filler-heavy ad-lib.", ["pace", "adlib"], mono, b =>
        {
            b.Read(0, b.LineEnd(2)).AdLib("um you know what I mean right").ReadToEnd(b.LineStart(4));
        }, wpm: 190);

        yield return Make("mono-slow-pauses", "Slow, dramatic delivery (110 wpm) with long pauses.", ["pace", "pause"], mono, b =>
        {
            b.Read(0, b.LineEnd(4)).Pause(6).Read(b.LineStart(5), b.LineEnd(8)).Pause(10).ReadToEnd(b.LineStart(9));
        }, wpm: 110);

        yield return Make("notes-clean", "Script full of inline and multi-line stage directions; only the spoken words are read.", ["clean", "directions"], notes, b => b.ReadToEnd(0));

        yield return Make("notes-pause-adlib", "Pauses where a multi-line direction says to act, plus an ad-lib about the product.", ["directions", "pause", "adlib"], notes, b =>
        {
            b.Read(0, b.LineEnd(7)).Pause(5)
             .Read(b.LineStart(9), b.LineEnd(11))
             .AdLib("and honestly it survived being dropped off the tailgate twice during testing")
             .Read(b.LineStart(12), b.LineEnd(14)).Pause(4)
             .ReadToEnd(b.LineStart(15));
        });

    }

    private static SyntheticCase Make(string name, string description, string[] tags, string scriptText,
        Action<SyntheticFixtureBuilder> define, double wpm = 150)
    {
        var builder = new SyntheticFixtureBuilder(ScriptParser.Parse(scriptText), wpm, seed: StableSeed(name));
        define(builder);
        var fixture = new Fixture
        {
            Name = name,
            Description = description + " Synthetic: generated timings, no audio.",
            Tags = ["synthetic", .. tags],
            Words = builder.Words,
        };
        return new SyntheticCase(fixture, scriptText, builder.Segments, wpm);
    }

    private static int StableSeed(string s)
    {
        unchecked
        {
            int h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h & 0x7fffffff;
        }
    }

    /// <summary>
    /// Splits a case's speech plan where the speaker changes, and says which voice reads each piece
    /// (speakers in order of first appearance, so the second speaker gets voice 1). Ad-libs belong
    /// to whoever spoke last. Scripts with one speaker or none come back unchanged, all voice 0.
    /// </summary>
    public static (IReadOnlyList<SpeechSegment> Segments, IReadOnlyList<int> Voices) SplitBySpeaker(SyntheticCase c)
    {
        var doc = ScriptParser.Parse(c.ScriptText);
        var speakers = ScriptSpeakers.For(doc);
        if (!speakers.IsMultiSpeaker) return (c.Segments, c.Segments.Select(_ => 0).ToList());

        var segments = new List<SpeechSegment>();
        var voices = new List<int>();
        int voice = 0;
        foreach (var segment in c.Segments)
        {
            var run = new List<(string Text, int? ScriptIndex, string Spoken)>();
            double pause = segment.PauseBefore;
            foreach (var w in segment.Words)
            {
                int wordVoice = w.ScriptIndex is { } i
                    ? Math.Max(0, speakers.ColourIndexOf(speakers.SpeakerOf(doc.Tokens[i].LineIndex)))
                    : voice;
                if (wordVoice != voice && run.Count > 0)
                {
                    segments.Add(new SpeechSegment(pause, run));
                    voices.Add(voice);
                    run = [];
                    pause = 0;
                }
                voice = wordVoice;
                run.Add(w);
            }
            if (run.Count > 0)
            {
                segments.Add(new SpeechSegment(pause, run));
                voices.Add(voice);
            }
        }
        return (segments, voices);
    }
}
