using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace ScriptPrompter.Core.Remote;

/// <summary>
/// A very small HTTP server for the phone remote, on the local network only. It serves one page
/// (bundled with the app, no internet needed) and a tiny API:
/// <list type="bullet">
/// <item><c>GET /</c>: the remote page.</item>
/// <item><c>GET /api/state?since=N</c>: the current snapshot, waiting up to 20 s for one newer than version N.</item>
/// <item><c>POST /api/command?name=next</c> (and <c>name=jump&amp;line=12</c>): one action.</item>
/// </list>
/// API calls need the pairing key in an <c>X-Remote-Key</c> header. Callers outside private and
/// link-local address ranges are refused before anything is read. Each request uses its own
/// connection, so a phone that sleeps or walks out of Wi-Fi range leaves nothing behind.
/// </summary>
public sealed class RemoteServer : IAsyncDisposable
{
    private const int MaxHeaderBytes = 8 * 1024;
    private const int MaxConcurrentRequests = 32;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RemoteHub _hub;
    private readonly string _key;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots = new(MaxConcurrentRequests);
    private readonly TimeSpan _longPoll;
    private Task? _acceptLoop;
    private long _lastSeenTicks;

    /// <param name="hub">Where snapshots come from and commands go.</param>
    /// <param name="key">Pairing key the phone must send.</param>
    /// <param name="port">TCP port; 0 picks a free one (tests).</param>
    /// <param name="bindAddress">Defaults to all IPv4 interfaces.</param>
    /// <param name="longPoll">How long a state request waits for a change.</param>
    public RemoteServer(RemoteHub hub, string key, int port = RemoteAccess.DefaultPort, IPAddress? bindAddress = null, TimeSpan? longPoll = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        _hub = hub;
        _key = key;
        _longPoll = longPoll ?? TimeSpan.FromSeconds(20);
        _listener = new TcpListener(bindAddress ?? IPAddress.Any, port);
    }

    /// <summary>The port actually listened on (after <see cref="Start"/>).</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>When a paired phone last asked for anything (UTC); null if none has yet.</summary>
    public DateTime? LastPhoneSeen
    {
        get
        {
            long ticks = Interlocked.Read(ref _lastSeenTicks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }

    /// <summary>Starts listening. Throws <see cref="SocketException"/> if the port is taken.</summary>
    public void Start()
    {
        _listener.Start();
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                if (_stop.IsCancellationRequested) return;
                continue;
            }

            if (client.Client.RemoteEndPoint is not IPEndPoint remote || !RemoteAccess.IsLocalNetwork(remote.Address)
                || !await _slots.WaitAsync(0).ConfigureAwait(false))
            {
                client.Dispose();
                continue;
            }
            _ = HandleClientAsync(client);
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            using (client)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                timeout.CancelAfter(ReadTimeout);
                var request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
                var response = request is null
                    ? Response.Text(400, "Bad request")
                    : await RouteAsync(request, _stop.Token).ConfigureAwait(false);
                await response.WriteAsync(stream, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // The phone went away, or the server is stopping. Nothing to clean up beyond the connection.
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task<Response> RouteAsync(Request request, CancellationToken cancellationToken)
    {
        if (request.Path is "/" or "/index.html")
        {
            return request.Method == "GET" ? Response.Html(PageHtml.Value) : Response.Text(405, "Method not allowed");
        }
        if (!request.Path.StartsWith("/api/", StringComparison.Ordinal)) return Response.Text(404, "Not found");
        if (!RemoteAccess.KeyMatches(_key, request.Header("x-remote-key"))) return Response.Text(401, "Pairing key missing or wrong");

        Interlocked.Exchange(ref _lastSeenTicks, DateTime.UtcNow.Ticks);
        switch (request.Path)
        {
            case "/api/state" when request.Method == "GET":
                long since = long.TryParse(request.Query("since"), out var v) ? v : -1;
                var snapshot = await _hub.WaitForChangeAsync(since, _longPoll, cancellationToken).ConfigureAwait(false);
                return Response.JsonOf(snapshot);
            case "/api/command" when request.Method == "POST":
                if (!RemoteCommand.TryParse(request.Query("name"), request.Query("line"), out var command)) return Response.Text(400, "Unknown command");
                _hub.Send(command);
                return Response.JsonOf(new { ok = true });
            case "/api/state" or "/api/command":
                return Response.Text(405, "Method not allowed");
            default:
                return Response.Text(404, "Not found");
        }
    }

    /// <summary>Reads the request line and headers (and discards a small body). Null if malformed or too large.</summary>
    private static async Task<Request?> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxHeaderBytes];
        int filled = 0, headerEnd = -1;
        while (headerEnd < 0)
        {
            if (filled == buffer.Length) return null;
            int read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0) return null;
            int searchFrom = Math.Max(0, filled - 3);
            filled += read;
            headerEnd = buffer.AsSpan(searchFrom, filled - searchFrom).IndexOf("\r\n\r\n"u8);
            if (headerEnd >= 0) headerEnd += searchFrom;
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length != 3 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        // Commands carry everything in the query; a body, if any, is ignored but must be small.
        if (headers.TryGetValue("content-length", out var len) && (!int.TryParse(len, out int n) || n < 0 || n > 1024)) return null;

        string target = parts[1];
        int q = target.IndexOf('?');
        string path = q < 0 ? target : target[..q];
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (q >= 0)
        {
            foreach (var pair in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                string name = Uri.UnescapeDataString(eq < 0 ? pair : pair[..eq]);
                query[name] = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            }
        }
        return new Request(parts[0], path, query, headers);
    }

    private static readonly Lazy<string> PageHtml = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ScriptPrompter.Core.Remote.remote.html")
            ?? throw new InvalidOperationException("The remote page is missing from the build.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    });

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on stop.
            }
        }
        _listener.Dispose();
        _stop.Dispose();
    }

    private sealed record Request(string Method, string Path, Dictionary<string, string> QueryValues, Dictionary<string, string> Headers)
    {
        public string? Query(string name) => QueryValues.TryGetValue(name, out var v) ? v : null;

        public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;
    }

    private sealed record Response(int Status, string ContentType, byte[] Body)
    {
        public static Response Text(int status, string text) => new(status, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text));

        public static Response Html(string html) => new(200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));

        public static Response JsonOf<T>(T value) => new(200, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(value, Json));

        public async Task WriteAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            string reason = Status switch
            {
                200 => "OK",
                400 => "Bad Request",
                401 => "Unauthorized",
                404 => "Not Found",
                405 => "Method Not Allowed",
                _ => "Error",
            };
            var head = $"HTTP/1.1 {Status} {reason}\r\nContent-Type: {ContentType}\r\nContent-Length: {Body.Length}\r\n"
                + "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(Body, cancellationToken).ConfigureAwait(false);
        }
    }
}
