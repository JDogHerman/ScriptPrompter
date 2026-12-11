using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace ScriptPrompter.Core.Remote;

/// <summary>Pairing key, the addresses a phone can reach, and which callers are allowed at all.</summary>
public static class RemoteAccess
{
    public const int DefaultPort = 8765;

    /// <summary>A random pairing key that is easy to type if the QR code cannot be scanned.</summary>
    public static string NewKey()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789"; // no 0/o, 1/l/i
        return RandomNumberGenerator.GetString(alphabet, 10);
    }

    /// <summary>Constant-time comparison so the key cannot be guessed one character at a time.</summary>
    public static bool KeyMatches(string? expected, string? given) =>
        !string.IsNullOrEmpty(expected) && given is not null
        && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(expected), System.Text.Encoding.UTF8.GetBytes(given));

    /// <summary>
    /// True for loopback, private (10/8, 172.16/12, 192.168/16), link-local, carrier-grade NAT
    /// (100.64/10, used by some hotspots) and IPv6 unique-local or link-local addresses. The remote
    /// only answers these, so even a port forwarded by mistake does not open it to the internet.
    /// </summary>
    public static bool IsLocalNetwork(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal;
        }
        return false;
    }

    /// <summary>
    /// This computer's IPv4 addresses on networks that are up, best first: interfaces with a gateway
    /// (the Wi-Fi or Ethernet the phone is likely on) before virtual adapters.
    /// </summary>
    public static IReadOnlyList<IPAddress> LocalAddresses()
    {
        var found = new List<(IPAddress Address, int Rank)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var props = nic.GetIPProperties();
                bool hasGateway = props.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && g.Address.AddressFamily == AddressFamily.InterNetwork);
                bool wireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || !IsLocalNetwork(ua.Address)) continue;
                    if (ua.Address.GetAddressBytes()[0] == 169) continue; // no DHCP lease; a phone cannot reach it
                    found.Add((ua.Address, (hasGateway ? 0 : 2) + (wireless ? 0 : 1)));
                }
            }
        }
        catch (NetworkInformationException)
        {
            // No address list: the window says the remote cannot find a network.
        }
        return found.OrderBy(f => f.Rank).Select(f => f.Address).Distinct().ToList();
    }

    /// <summary>The address to open on the phone, with the pairing key so it is remembered.</summary>
    public static string PairingUrl(IPAddress address, int port, string key) => $"http://{address}:{port}/?k={key}";
}
