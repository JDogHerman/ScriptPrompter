using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Remote;
using ScriptPrompter.Core.Script;
using ScriptPrompter.Core.Tracking;

namespace ScriptPrompter.Core.Tests;

public class ScriptNavigatorTests
{
    private static readonly ScriptDocument Doc = ScriptParser.Parse(
        "[INTRO]\none two three\nfour five six\n\n(Part two: the middle)\nseven eight\nnine ten");

    [Fact]
    public void PositionForLine_is_just_before_the_lines_first_word()
    {
        Assert.Equal(-1, ScriptNavigator.PositionForLine(Doc, 0)); // a direction line: next words are "one"
        Assert.Equal(2, ScriptNavigator.PositionForLine(Doc, 2));  // before "four"
        Assert.Equal(5, ScriptNavigator.PositionForLine(Doc, 4));  // before "seven"
    }

    [Fact]
    public void MoveLines_skips_directions_and_blank_lines_and_stops_at_the_ends()
    {
        Assert.Equal(2, ScriptNavigator.MoveLines(Doc, -1, 1));   // line 1 -> line 2
        Assert.Equal(5, ScriptNavigator.MoveLines(Doc, 3, 1));    // "four..." -> "seven..." past blank and direction
        Assert.Equal(-1, ScriptNavigator.MoveLines(Doc, 3, -5));  // clamps at the first line
        Assert.Equal(7, ScriptNavigator.MoveLines(Doc, 0, 99));   // clamps at the last line ("nine ten")
    }

    [Fact]
    public void Sections_are_direction_lines_without_their_brackets()
    {
        var sections = ScriptNavigator.Sections(Doc);
        Assert.Equal([new ScriptSection(0, "INTRO"), new ScriptSection(4, "Part two: the middle")], sections);
    }

    [Fact]
    public void Sections_fall_back_to_paragraphs_and_shorten_long_titles()
    {
        var doc = ScriptParser.Parse("Welcome everyone to the show tonight, we have a great deal to cover\nsecond line\n\nNext part starts here");
        var sections = ScriptNavigator.Sections(doc, maxTitleLength: 30);
        Assert.Equal(2, sections.Count);
        Assert.Equal(0, sections[0].LineIndex);
        Assert.Equal("Welcome everyone to the show…", sections[0].Title);
        Assert.Equal(new ScriptSection(3, "Next part starts here"), sections[1]);
    }

    [Fact]
    public void LineContext_moves_on_once_a_line_is_finished()
    {
        Assert.Equal(("one two three", "four five six"), ScriptNavigator.LineContext(Doc, -1));
        Assert.Equal(("one two three", "four five six"), ScriptNavigator.LineContext(Doc, 1));
        Assert.Equal(("four five six", "seven eight"), ScriptNavigator.LineContext(Doc, 2)); // "three" said
        Assert.Equal(("nine ten", ""), ScriptNavigator.LineContext(Doc, 9));
    }

    [Fact]
    public void Reading_line_number_follows_a_jump()
    {
        int position = ScriptNavigator.PositionForLine(Doc, 5); // "seven eight", third spoken line
        Assert.Equal(5, ScriptNavigator.ReadingLine(Doc, position));
        Assert.Equal(3, ScriptNavigator.ReadingLineNumber(Doc, position));
        Assert.Equal(1, ScriptNavigator.ReadingLineNumber(Doc, -1));
        Assert.Equal(4, ScriptNavigator.ReadingLineNumber(Doc, 9));
    }
}

public class RemoteCommandTests
{
    [Theory]
    [InlineData("toggle", RemoteCommandKind.Toggle)]
    [InlineData("NEXT", RemoteCommandKind.NextLine)]
    [InlineData("lead-more", RemoteCommandKind.LeadMore)]
    [InlineData("text-smaller", RemoteCommandKind.TextSmaller)]
    public void Parses_names(string name, RemoteCommandKind kind)
    {
        Assert.True(RemoteCommand.TryParse(name, null, out var c));
        Assert.Equal(kind, c.Kind);
    }

    [Fact]
    public void Jump_needs_a_line_number()
    {
        Assert.True(RemoteCommand.TryParse("jump", "12", out var c));
        Assert.Equal(new RemoteCommand(RemoteCommandKind.JumpToLine, 12), c);
        Assert.False(RemoteCommand.TryParse("jump", null, out _));
        Assert.False(RemoteCommand.TryParse("jump", "-3", out _));
        Assert.False(RemoteCommand.TryParse("explode", null, out _));
        Assert.False(RemoteCommand.TryParse(null, null, out _));
    }
}

public class RemoteAccessTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("100.70.1.1", true)]
    [InlineData("169.254.3.4", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("::ffff:192.168.0.9", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("2001:4860::8888", false)]
    public void Only_local_networks_are_allowed(string address, bool allowed) =>
        Assert.Equal(allowed, RemoteAccess.IsLocalNetwork(IPAddress.Parse(address)));

    [Fact]
    public void Keys_are_random_and_compared_exactly()
    {
        string a = RemoteAccess.NewKey(), b = RemoteAccess.NewKey();
        Assert.Equal(10, a.Length);
        Assert.NotEqual(a, b);
        Assert.True(RemoteAccess.KeyMatches(a, a));
        Assert.False(RemoteAccess.KeyMatches(a, b));
        Assert.False(RemoteAccess.KeyMatches(a, null));
        Assert.False(RemoteAccess.KeyMatches("", ""));
    }

    [Fact]
    public void Pairing_url_carries_the_key() =>
        Assert.Equal("http://192.168.1.5:8765/?k=abc", RemoteAccess.PairingUrl(IPAddress.Parse("192.168.1.5"), 8765, "abc"));
}

public class RemoteHubTests
{
    private static readonly ScriptDocument Doc = ScriptParser.Parse("[INTRO]\none two three\nfour five six");

    private static RemoteSnapshot Snap(int position, bool listening = true) =>
        RemoteSnapshot.Create(Doc, 1, "test.txt", position, listening, modelLoaded: true, TrackingState.Locked, 2, 48);

    [Fact]
    public void Snapshot_describes_the_place()
    {
        var s = Snap(3);
        Assert.True(s.HasScript);
        Assert.Equal("following", s.Level);
        Assert.Equal("Following", s.Status);
        Assert.Equal(2, s.LineNumber);
        Assert.Equal(2, s.LineCount);
        Assert.Equal("four five six", s.CurrentLine);
        Assert.Equal([new ScriptSection(0, "INTRO")], s.Sections);
        Assert.Equal("idle", Snap(3, listening: false).Level);
    }

    [Fact]
    public void Publishing_the_same_content_does_not_wake_phones()
    {
        var hub = new RemoteHub();
        hub.Publish(Snap(0));
        long v = hub.Current.Version;
        hub.Publish(Snap(0));
        Assert.Equal(v, hub.Current.Version);
        hub.Publish(Snap(3));
        Assert.Equal(v + 1, hub.Current.Version);
    }

    [Fact]
    public async Task A_waiting_phone_wakes_on_change_or_times_out()
    {
        var hub = new RemoteHub();
        hub.Publish(Snap(0));
        long v = hub.Current.Version;

        var timedOut = await hub.WaitForChangeAsync(v, TimeSpan.FromMilliseconds(50));
        Assert.Equal(v, timedOut.Version);

        var waiting = hub.WaitForChangeAsync(v, TimeSpan.FromSeconds(10));
        Assert.False(waiting.IsCompleted);
        hub.Publish(Snap(3));
        var changed = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(v + 1, changed.Version);

        var stale = await hub.WaitForChangeAsync(v, TimeSpan.FromSeconds(10)).WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(v + 1, stale.Version); // already behind: answers at once
    }
}

public sealed class RemoteServerTests : IAsyncLifetime
{
    private const string Key = "testkey123";
    private readonly RemoteHub _hub = new();
    private readonly List<RemoteCommand> _received = [];
    private RemoteServer _server = null!;
    private HttpClient _http = null!;

    public Task InitializeAsync()
    {
        _hub.CommandReceived += (_, c) => { lock (_received) _received.Add(c); };
        _hub.Publish(RemoteSnapshot.Create(ScriptParser.Parse("one two\nthree four"), 7, "talk.txt", -1, false, true, TrackingState.Waiting, 2, 48));
        _server = new RemoteServer(_hub, Key, port: 0, bindAddress: IPAddress.Loopback, longPoll: TimeSpan.FromMilliseconds(200));
        _server.Start();
        _http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}/") };
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    private HttpRequestMessage Api(HttpMethod method, string path, string? key = Key)
    {
        var request = new HttpRequestMessage(method, path);
        if (key is not null) request.Headers.Add("X-Remote-Key", key);
        return request;
    }

    [Fact]
    public async Task Serves_the_page_without_a_key_and_with_no_outside_resources()
    {
        var response = await _http.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        string html = await response.Content.ReadAsStringAsync();
        Assert.Contains("ScriptPrompter remote", html);
        Assert.DoesNotContain("https://", html); // offline: nothing fetched from the internet
        Assert.Null(_server.LastPhoneSeen);
    }

    [Fact]
    public async Task Api_needs_the_pairing_key()
    {
        var none = await _http.SendAsync(Api(HttpMethod.Get, "/api/state", key: null));
        var wrong = await _http.SendAsync(Api(HttpMethod.Post, "/api/command?name=toggle", key: "nope"));
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Empty(_received);
    }

    [Fact]
    public async Task State_returns_the_snapshot_as_json()
    {
        var response = await _http.SendAsync(Api(HttpMethod.Get, "/api/state?since=-1"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("talk.txt", json.GetProperty("scriptName").GetString());
        Assert.Equal(7, json.GetProperty("scriptId").GetInt32());
        Assert.Equal("one two", json.GetProperty("currentLine").GetString());
        Assert.False(json.GetProperty("listening").GetBoolean());
        Assert.NotNull(_server.LastPhoneSeen);
    }

    [Fact]
    public async Task State_waits_for_a_change()
    {
        long v = _hub.Current.Version;
        var pending = _http.SendAsync(Api(HttpMethod.Get, $"/api/state?since={v}"));
        await Task.Delay(50);
        _hub.Publish(_hub.Current with { Listening = true });
        var json = await (await pending).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(v + 1, json.GetProperty("version").GetInt64());
        Assert.True(json.GetProperty("listening").GetBoolean());
    }

    [Fact]
    public async Task Commands_reach_the_hub()
    {
        Assert.Equal(HttpStatusCode.OK, (await _http.SendAsync(Api(HttpMethod.Post, "/api/command?name=next"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _http.SendAsync(Api(HttpMethod.Post, "/api/command?name=jump&line=4"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.SendAsync(Api(HttpMethod.Post, "/api/command?name=fly"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await _http.SendAsync(Api(HttpMethod.Get, "/api/command?name=next"))).StatusCode);
        lock (_received)
        {
            Assert.Equal([new RemoteCommand(RemoteCommandKind.NextLine), new RemoteCommand(RemoteCommandKind.JumpToLine, 4)], _received);
        }
    }

    [Fact]
    public async Task Unknown_paths_and_garbage_are_refused()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/secret")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.SendAsync(Api(HttpMethod.Get, "/api/other"))).StatusCode);

        using var tcp = new System.Net.Sockets.TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, _server.Port);
        var stream = tcp.GetStream();
        await stream.WriteAsync("NONSENSE\r\n\r\n"u8.ToArray());
        var buffer = new byte[256];
        int n = await stream.ReadAsync(buffer);
        Assert.StartsWith("HTTP/1.1 400", System.Text.Encoding.ASCII.GetString(buffer, 0, n));
    }

    [Fact]
    public async Task Stops_cleanly_with_a_phone_waiting()
    {
        // Its own server with a long poll that cannot run out first: with the shared 200 ms poll, a slow
        // CI machine could answer the phone normally before the stop, and then nothing is thrown.
        await using var server = new RemoteServer(_hub, Key, port: 0, bindAddress: IPAddress.Loopback, longPoll: TimeSpan.FromSeconds(30));
        server.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };
        var pending = http.SendAsync(Api(HttpMethod.Get, $"/api/state?since={_hub.Current.Version}"));
        await Task.Delay(50);
        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<Exception>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
