using System.Buffers.Binary;
using System.Text;

namespace ScriptPrompter.Speech;

/// <summary>Minimal WAV reader and writer: PCM 16-bit or 32-bit float, any channel count, resampled to mono.</summary>
public static class WavFile
{
    /// <summary>Speech engines here all take 16 kHz mono.</summary>
    public const int SpeechSampleRate = 16000;

    /// <summary>Reads a WAV file as mono samples in -1..1 at <see cref="SpeechSampleRate"/>.</summary>
    public static float[] ReadMono16k(string path)
    {
        var (samples, rate) = ReadMono(path);
        return Resample(samples, rate, SpeechSampleRate);
    }

    public static (float[] Samples, int SampleRate) ReadMono(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 12 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" || Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
        {
            throw new InvalidDataException($"{path} is not a WAV file");
        }

        int format = 0, channels = 0, rate = 0, bits = 0;
        int pos = 12;
        while (pos + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, pos, 4);
            int size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(pos + 4));
            int body = pos + 8;
            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 2));
                rate = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 14));
                if (format == 0xFFFE && size >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(body + 24));
            }
            else if (id == "data")
            {
                if (channels == 0) throw new InvalidDataException($"{path}: data chunk before fmt chunk");
                size = Math.Min(size, bytes.Length - body);
                return (Decode(bytes.AsSpan(body, size), format, channels, bits, path), rate);
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException($"{path}: no data chunk");
    }

    private static float[] Decode(ReadOnlySpan<byte> data, int format, int channels, int bits, string path)
    {
        int bytesPerSample = bits / 8;
        int frames = data.Length / (bytesPerSample * channels);
        var mono = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                var s = data.Slice((f * channels + c) * bytesPerSample, bytesPerSample);
                sum += (format, bits) switch
                {
                    (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                    (1, 24) => ((s[0] | (s[1] << 8) | (s[2] << 16)) << 8 >> 8) / 8388608f,
                    (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                    (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(s),
                    _ => throw new InvalidDataException($"{path}: unsupported WAV format {format}, {bits}-bit"),
                };
            }
            mono[f] = sum / channels;
        }
        return mono;
    }

    /// <summary>Linear-interpolation resampler; good enough for speech recognition input.</summary>
    public static float[] Resample(float[] samples, int fromRate, int toRate)
    {
        if (fromRate == toRate || samples.Length == 0) return samples;
        int n = (int)((long)samples.Length * toRate / fromRate);
        var result = new float[n];
        double step = (double)fromRate / toRate;
        for (int i = 0; i < n; i++)
        {
            double x = i * step;
            int i0 = (int)x;
            int i1 = Math.Min(i0 + 1, samples.Length - 1);
            double frac = x - i0;
            result[i] = (float)(samples[i0] * (1 - frac) + samples[i1] * frac);
        }
        return result;
    }

    /// <summary>Writes mono 16-bit PCM.</summary>
    public static void WriteMono16(string path, ReadOnlySpan<float> samples, int sampleRate)
    {
        using var stream = File.Create(path);
        using var w = new BinaryWriter(stream);
        int dataBytes = samples.Length * 2;
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(dataBytes);
        foreach (var s in samples) w.Write((short)Math.Clamp(s * 32767f, -32768f, 32767f));
    }
}
