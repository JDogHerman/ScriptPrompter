using System.Net;
using System.Net.Sockets;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Osc;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tests;

public class OscMessageTests
{
    [Fact]
    public void Encodes_the_OSC_spec_example()
    {
        // From the OSC 1.0 specification: "/oscillator/4/frequency" ,f 440.0
        var bytes = new OscMessage("/oscillator/4/frequency", 440.0f).Encode();
        byte[] expected =
        [
            0x2f, 0x6f, 0x73, 0x63, 0x69, 0x6c, 0x6c, 0x61, 0x74, 0x6f, 0x72, 0x2f, 0x34, 0x2f, 0x66, 0x72,
            0x65, 0x71, 0x75, 0x65, 0x6e, 0x63, 0x79, 0x00, 0x2c, 0x66, 0x00, 0x00, 0x43, 0xdc, 0x00, 0x00,
        ];
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void Strings_are_padded_with_at_least_one_zero()
    {
        var bytes = new OscMessage("/abc").Encode(); // 4 chars: needs 4 zero bytes, then ","+3 zeros
        Assert.Equal(12, bytes.Length);
        Assert.Equal((byte)',', bytes[8]);
    }

    [Fact]
    public void Round_trips_ints_floats_and_strings()
    {
        var message = new OscMessage("/scriptprompter/line", 12, 0.5f, "Good evening, everyone");
        Assert.Equal(message, OscMessage.Decode(message.Encode()));
    }

    [Fact]
    public void Rejects_addresses_without_a_slash()
    {
        Assert.Throws<ArgumentException>(() => new OscMessage("cue/1/go").Encode());
    }
}

public class OscCuesTests
{
    [Fact]
    public void Finds_cue_markers_and_the_word_before_each()
    {
        var doc = ScriptParser.Parse("[CUE 1]\nGood evening everyone [cue 2.5] and welcome\n[OSC /lights/fade 3 0.5 \"house\" warm]\nLet's begin");
        var cues = OscCues.Find(doc);
        Assert.Equal(3, cues.Count);

        Assert.Equal(-1, cues[0].AfterPosition); // nothing before it: fires on start
        Assert.Equal(new OscMessage("/cue/1/go"), cues[0].Message);

        Assert.Equal(2, cues[1].AfterPosition); // after "everyone"
        Assert.Equal("2.5", cues[1].Label);
        Assert.Equal(new OscMessage("/cue/2.5/go"), cues[1].Message);

        Assert.Equal(4, cues[2].AfterPosition); // after "welcome"
        Assert.Equal(new OscMessage("/lights/fade", 3, 0.5f, "house", "warm"), cues[2].Message);
    }

    [Fact]
    public void Ignores_other_brackets_and_malformed_markers()
    {
        var doc = ScriptParser.Parse("[pause] one [CUE] two [OSC no-slash] three [CUE a/b] four (CUE 3)");
        Assert.Empty(OscCues.Find(doc));
    }

    [Fact]
    public void Cue_lines_are_not_section_headings()
    {
        var doc = ScriptParser.Parse("[INTRO]\n[CUE 1]\none two\n[OSC /lights/go]\nthree");
        Assert.Equal(["INTRO"], ScriptPrompter.Core.Tracking.ScriptNavigator.Sections(doc).Select(s => s.Title));
    }

    [Fact]
    public void Markers_do_not_change_the_tracked_words()
    {
        var plain = ScriptParser.Parse("Good evening everyone and welcome");
        var marked = ScriptParser.Parse("[CUE 1]\nGood evening everyone [CUE 2] and welcome");
        Assert.Equal(plain.Tokens.Select(t => t.Text), marked.Tokens.Select(t => t.Text));
    }
}

public class OscFeedTests
{
    // Tokens: 0 good 1 evening 2 everyone 3 and 4 welcome 5 let's 6 begin
    private static readonly ScriptDocument Doc = ScriptParser.Parse(
        "[CUE 1]\nGood evening everyone [CUE 2] and welcome\nLet's begin [CUE 3]");

    private static List<string> Cues(IEnumerable<OscMessage> messages) =>
        messages.Where(m => m.Address.StartsWith("/cue/")).Select(m => m.Address).ToList();

    [Fact]
    public void Sends_full_state_once_then_only_changes()
    {
        var feed = new OscFeed();
        var first = feed.Update(Doc, -1, false, TrackingState.Waiting, fromTracking: false);
        Assert.Contains(new OscMessage("/scriptprompter/running", 0), first);
        Assert.Contains(new OscMessage("/scriptprompter/state", "paused"), first);
        Assert.Contains(new OscMessage("/scriptprompter/line", 2, "Good evening everyone [CUE 2] and welcome"), first);
        Assert.Contains(new OscMessage("/scriptprompter/word", 0, ""), first);
        Assert.Empty(feed.Update(Doc, -1, false, TrackingState.Waiting, fromTracking: false));

        var moved = feed.Update(Doc, 1, false, TrackingState.Waiting, fromTracking: false);
        Assert.Equal([new OscMessage("/scriptprompter/word", 2, "evening"), new OscMessage("/scriptprompter/progress", 0.2857f)], moved);
    }

    [Fact]
    public void Reports_running_and_tracking_state()
    {
        var feed = new OscFeed("show/");
        feed.Update(Doc, -1, false, TrackingState.Waiting, false);
        var started = feed.Update(Doc, -1, true, TrackingState.Waiting, false);
        Assert.Contains(new OscMessage("/show/running", 1), started);
        Assert.Contains(new OscMessage("/show/state", "following"), started);
        Assert.Contains(new OscMessage("/show/state", "holding"), feed.Update(Doc, -1, true, TrackingState.OffScript, true));
        Assert.Contains(new OscMessage("/show/state", "searching"), feed.Update(Doc, -1, true, TrackingState.Searching, true));
    }

    [Fact]
    public void Cues_fire_once_as_the_speaker_reaches_them()
    {
        var feed = new OscFeed();
        feed.Update(Doc, -1, false, TrackingState.Waiting, false);
        Assert.Equal(["/cue/1/go"], Cues(feed.Update(Doc, -1, true, TrackingState.Waiting, false)));
        Assert.Empty(Cues(feed.Update(Doc, 1, true, TrackingState.Locked, true)));
        var reached = feed.Update(Doc, 2, true, TrackingState.Locked, true);
        Assert.Equal(["/cue/2/go"], Cues(reached));
        Assert.Contains(new OscMessage("/scriptprompter/cue", "2"), reached);
        Assert.Empty(Cues(feed.Update(Doc, 2, false, TrackingState.Locked, false))); // pause
        Assert.Empty(Cues(feed.Update(Doc, 2, true, TrackingState.Locked, false)));  // resume: already fired
        Assert.Equal(["/cue/3/go"], Cues(feed.Update(Doc, 6, true, TrackingState.Locked, true)));
    }

    [Fact]
    public void Manual_moves_never_fire_cues_but_moving_back_rearms_them()
    {
        var feed = new OscFeed();
        feed.Update(Doc, -1, true, TrackingState.Waiting, false); // cue 1 fires on start
        Assert.Empty(Cues(feed.Update(Doc, 4, true, TrackingState.Locked, false))); // jumped past cue 2
        Assert.Empty(Cues(feed.Update(Doc, 5, true, TrackingState.Locked, true)));
        Assert.Empty(Cues(feed.Update(Doc, 0, true, TrackingState.Locked, false))); // back before cue 2
        Assert.Equal(["/cue/2/go"], Cues(feed.Update(Doc, 2, true, TrackingState.Locked, true)));
    }

    [Fact]
    public void A_cue_just_ahead_of_a_manual_move_fires_on_start()
    {
        var feed = new OscFeed();
        feed.Update(Doc, -1, false, TrackingState.Waiting, false);
        feed.Update(Doc, 2, false, TrackingState.Waiting, false); // clicked to just after "everyone"
        Assert.Equal(["/cue/2/go"], Cues(feed.Update(Doc, 2, true, TrackingState.Waiting, false)));
    }

    [Fact]
    public void A_long_tracking_jump_passes_cues_without_firing()
    {
        var words = string.Join(' ', Enumerable.Range(0, 60).Select(i => $"w{i}"));
        var doc = ScriptParser.Parse($"start [CUE 9] {words}");
        var feed = new OscFeed();
        feed.Update(doc, 0, true, TrackingState.Locked, false);
        Assert.Empty(Cues(feed.Update(doc, 50, true, TrackingState.Locked, true)));
        Assert.Empty(Cues(feed.Update(doc, 51, true, TrackingState.Locked, true)));
    }

    [Fact]
    public void A_new_script_arms_only_the_cues_ahead()
    {
        var feed = new OscFeed();
        feed.Update(Doc, 3, true, TrackingState.Locked, false);
        var edited = ScriptParser.Parse("[CUE 1]\nGood evening everyone [CUE 2] and welcome\nLet's begin [CUE 4]");
        Assert.Empty(Cues(feed.Update(edited, 3, true, TrackingState.Locked, true)));
        Assert.Equal(["/cue/4/go"], Cues(feed.Update(edited, 6, true, TrackingState.Locked, true)));
    }

    [Theory]
    [InlineData("/scriptprompter", "/scriptprompter")]
    [InlineData("show/", "/show")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void Normalizes_the_prefix(string? given, string expected) => Assert.Equal(expected, OscFeed.NormalizePrefix(given));
}

public class OscSenderTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("192.168.1.20")]
    [InlineData("10.0.0.255")]
    public void Allows_this_computer_and_local_network_addresses(string host)
    {
        Assert.NotNull(OscSender.ParseTarget(host, 53000, out var error));
        Assert.Null(error);
    }

    [Theory]
    [InlineData("8.8.8.8", 53000)]
    [InlineData("qlab.example.com", 53000)]
    [InlineData("", 53000)]
    [InlineData("127.0.0.1", 0)]
    [InlineData("127.0.0.1", 70000)]
    public void Refuses_internet_addresses_names_and_bad_ports(string host, int port)
    {
        Assert.Null(OscSender.ParseTarget(host, port, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public async Task Sends_datagrams_to_the_target()
    {
        using var listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
        using var sender = OscSender.Create("127.0.0.1", port, out _)!;
        sender.Send([new OscMessage("/cue/7/go")]);
        var received = await listener.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new OscMessage("/cue/7/go"), OscMessage.Decode(received.Buffer));
        Assert.Equal(1, sender.Sent);
        Assert.Null(sender.LastError);
    }
}
