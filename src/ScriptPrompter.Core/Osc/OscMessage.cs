using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ScriptPrompter.Core.Osc;

/// <summary>
/// One Open Sound Control 1.0 message: an address such as <c>/cue/12/go</c> and its arguments.
/// Arguments may be <see cref="int"/>, <see cref="float"/> or <see cref="string"/>.
/// </summary>
public sealed record OscMessage(string Address, IReadOnlyList<object> Args)
{
    public OscMessage(string address, params object[] args) : this(address, (IReadOnlyList<object>)args)
    {
    }

    /// <summary>The bytes of one UDP datagram (OSC 1.0: big-endian, every part padded to 4 bytes).</summary>
    public byte[] Encode()
    {
        if (!Address.StartsWith('/')) throw new ArgumentException($"An OSC address must start with '/': {Address}");
        var tags = new StringBuilder(",");
        foreach (var arg in Args)
        {
            tags.Append(arg switch
            {
                int => 'i',
                float => 'f',
                string => 's',
                _ => throw new ArgumentException($"Unsupported OSC argument type {arg?.GetType().Name ?? "null"}"),
            });
        }

        using var stream = new MemoryStream();
        WriteString(stream, Address);
        WriteString(stream, tags.ToString());
        Span<byte> four = stackalloc byte[4];
        foreach (var arg in Args)
        {
            switch (arg)
            {
                case int i:
                    BinaryPrimitives.WriteInt32BigEndian(four, i);
                    stream.Write(four);
                    break;
                case float f:
                    BinaryPrimitives.WriteSingleBigEndian(four, f);
                    stream.Write(four);
                    break;
                case string s:
                    WriteString(stream, s);
                    break;
            }
        }
        return stream.ToArray();
    }

    /// <summary>Reads a datagram back (used by tests and by the log line in the window).</summary>
    public static OscMessage Decode(ReadOnlySpan<byte> data)
    {
        int offset = 0;
        string address = ReadString(data, ref offset);
        string tags = offset < data.Length ? ReadString(data, ref offset) : ",";
        var args = new List<object>();
        foreach (char tag in tags.AsSpan(1))
        {
            switch (tag)
            {
                case 'i':
                    args.Add(BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4)));
                    offset += 4;
                    break;
                case 'f':
                    args.Add(BinaryPrimitives.ReadSingleBigEndian(data.Slice(offset, 4)));
                    offset += 4;
                    break;
                case 's':
                    args.Add(ReadString(data, ref offset));
                    break;
                default:
                    throw new FormatException($"Unsupported OSC type tag '{tag}'");
            }
        }
        return new OscMessage(address, args);
    }

    /// <summary>"/cue/12/go" or "/scriptprompter/line 3 "Good evening"": for the window's status line.</summary>
    public override string ToString()
    {
        if (Args.Count == 0) return Address;
        return Address + " " + string.Join(' ', Args.Select(a => a switch
        {
            string s => "\"" + s + "\"",
            float f => f.ToString("0.###", CultureInfo.InvariantCulture),
            _ => Convert.ToString(a, CultureInfo.InvariantCulture),
        }));
    }

    public bool Equals(OscMessage? other) =>
        other is not null && Address == other.Address && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => HashCode.Combine(Address, Args.Count);

    private static void WriteString(Stream stream, string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        stream.Write(bytes);
        int pad = 4 - bytes.Length % 4; // at least one zero terminator
        for (int i = 0; i < pad; i++) stream.WriteByte(0);
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int offset)
    {
        int end = data[offset..].IndexOf((byte)0);
        if (end < 0) throw new FormatException("Unterminated OSC string");
        string s = Encoding.UTF8.GetString(data.Slice(offset, end));
        offset += (end / 4 + 1) * 4;
        return s;
    }
}
