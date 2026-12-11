using System.Net;
using System.Net.Sockets;
using ScriptPrompter.Core.Remote;

namespace ScriptPrompter.Core.Osc;

/// <summary>
/// Sends OSC messages as UDP datagrams to one target on this computer or its local network.
/// Thin on purpose: what to send is decided by <see cref="OscFeed"/>. Sending never throws, since
/// show control must not interrupt prompting; the last failure is kept for the window to show.
/// </summary>
public sealed class OscSender : IDisposable
{
    public const int DefaultPort = 53000; // QLab's OSC port

    private readonly UdpClient _udp;

    private OscSender(IPEndPoint target)
    {
        Target = target;
        _udp = new UdpClient(target.AddressFamily) { EnableBroadcast = true };
    }

    public IPEndPoint Target { get; }

    /// <summary>Messages sent since this sender was created.</summary>
    public int Sent { get; private set; }

    public OscMessage? LastSent { get; private set; }

    /// <summary>Why the last send failed, or null when the last send worked.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// A sender for a host (an IP address or "localhost") and port. Returns null with a reason when the
    /// target is not allowed: only this computer and private, local-network addresses are, never the internet.
    /// </summary>
    public static OscSender? Create(string? host, int port, out string? error)
    {
        var target = ParseTarget(host, port, out error);
        return target is null ? null : new OscSender(target);
    }

    public static IPEndPoint? ParseTarget(string? host, int port, out string? error)
    {
        error = null;
        if (port is < 1 or > 65535)
        {
            error = "The port must be between 1 and 65535.";
            return null;
        }
        var h = (host ?? "").Trim();
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) h = "127.0.0.1";
        // Only addresses, never names: looking up a name could reach a DNS server on the internet.
        if (!IPAddress.TryParse(h, out var address))
        {
            error = "Enter the IP address of the show-control computer (for example 192.168.1.20), or 127.0.0.1 for this computer.";
            return null;
        }
        if (!RemoteAccess.IsLocalNetwork(address))
        {
            error = $"{address} is not on a local network. OSC is only sent to this computer or to private addresses (10.x, 172.16–31.x, 192.168.x).";
            return null;
        }
        return new IPEndPoint(address, port);
    }

    public void Send(IEnumerable<OscMessage> messages)
    {
        foreach (var message in messages)
        {
            try
            {
                var bytes = message.Encode();
                _udp.Send(bytes, bytes.Length, Target);
                Sent++;
                LastSent = message;
                LastError = null;
            }
            catch (Exception ex) when (ex is SocketException or ArgumentException or ObjectDisposedException)
            {
                LastError = ex.Message;
            }
        }
    }

    public void Dispose() => _udp.Dispose();
}
