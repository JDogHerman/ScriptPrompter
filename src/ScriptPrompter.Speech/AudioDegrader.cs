namespace ScriptPrompter.Speech;

/// <summary>
/// Makes clean test audio harder, the way a laptop in a real room does: background noise at a
/// chosen signal-to-noise ratio and simple synthetic reverb. Deterministic for a given seed.
/// </summary>
public static class AudioDegrader
{
    /// <summary>
    /// Mixes <paramref name="noise"/> (looped as needed) under <paramref name="speech"/> so the
    /// speech is <paramref name="snrDb"/> decibels louder than the noise, measured over voiced audio.
    /// </summary>
    public static float[] MixAtSnr(float[] speech, float[] noise, double snrDb)
    {
        if (noise.Length == 0) return speech;
        double speechPower = VoicedPower(speech);
        double noisePower = Power(noise);
        if (speechPower <= 0 || noisePower <= 0) return speech;

        double gain = Math.Sqrt(speechPower / (noisePower * Math.Pow(10, snrDb / 10)));
        var mixed = new float[speech.Length];
        float peak = 0;
        for (int i = 0; i < speech.Length; i++)
        {
            mixed[i] = speech[i] + (float)(noise[i % noise.Length] * gain);
            peak = Math.Max(peak, Math.Abs(mixed[i]));
        }
        if (peak > 0.99f)
        {
            float scale = 0.99f / peak;
            for (int i = 0; i < mixed.Length; i++) mixed[i] *= scale;
        }
        return mixed;
    }

    /// <summary>Pink (1/f) noise, the usual stand-in for fans, air conditioning and room hum.</summary>
    public static float[] PinkNoise(int length, int seed)
    {
        // Paul Kellet's refined filter on white noise.
        var rng = new Random(seed);
        var result = new float[length];
        double b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0;
        for (int i = 0; i < length; i++)
        {
            double white = rng.NextDouble() * 2 - 1;
            b0 = 0.99886 * b0 + white * 0.0555179;
            b1 = 0.99332 * b1 + white * 0.0750759;
            b2 = 0.96900 * b2 + white * 0.1538520;
            b3 = 0.86650 * b3 + white * 0.3104856;
            b4 = 0.55000 * b4 + white * 0.5329522;
            b5 = -0.7616 * b5 - white * 0.0168980;
            result[i] = (float)((b0 + b1 + b2 + b3 + b4 + b5 + b6 + white * 0.5362) * 0.11);
            b6 = white * 0.115926;
        }
        return result;
    }

    /// <summary>
    /// Crowd babble: several copies of other speech, pitch-shifted by resampling and offset in time,
    /// summed. Unlike steady noise, babble contains real words, which is the hard case for tracking.
    /// </summary>
    public static float[] Babble(float[] otherSpeech, int length, int voices, int seed)
    {
        var rng = new Random(seed);
        var result = new float[length];
        for (int v = 0; v < voices; v++)
        {
            double rate = 0.8 + rng.NextDouble() * 0.45;
            var shifted = WavFile.Resample(otherSpeech, WavFile.SpeechSampleRate, (int)(WavFile.SpeechSampleRate * rate));
            if (shifted.Length == 0) continue;
            int offset = rng.Next(shifted.Length);
            for (int i = 0; i < length; i++) result[i] += shifted[(i + offset) % shifted.Length];
        }
        return result;
    }

    /// <summary>
    /// Convolves with a synthetic room impulse response: exponentially decaying noise with the given
    /// RT60 (seconds for the tail to fall by 60 dB). 0.3 s is a small office, 0.8 s a hall.
    /// </summary>
    public static float[] Reverb(float[] audio, double rt60, double wet, int seed)
    {
        if (rt60 <= 0 || wet <= 0) return audio;
        var rng = new Random(seed);
        int irLength = (int)(rt60 * WavFile.SpeechSampleRate);
        var ir = new float[irLength];
        double decay = Math.Log(1000) / irLength; // amplitude falls 60 dB over the tail
        double energy = 0;
        for (int i = 0; i < irLength; i++)
        {
            ir[i] = (float)((rng.NextDouble() * 2 - 1) * Math.Exp(-decay * i));
            energy += ir[i] * ir[i];
        }
        float norm = (float)(1 / Math.Sqrt(energy));

        // Sparse convolution: every 4th tap is enough for a test reverb and keeps it fast.
        var result = new float[audio.Length];
        float peak = 0;
        for (int n = 0; n < audio.Length; n++)
        {
            double acc = 0;
            int max = Math.Min(irLength, n + 1);
            for (int k = 0; k < max; k += 4) acc += audio[n - k] * ir[k];
            result[n] = (float)((1 - wet) * audio[n] + wet * acc * norm * 2);
            peak = Math.Max(peak, Math.Abs(result[n]));
        }
        if (peak > 0.99f)
        {
            float scale = 0.99f / peak;
            for (int i = 0; i < result.Length; i++) result[i] *= scale;
        }
        return result;
    }

    private static double Power(float[] x)
    {
        double sum = 0;
        foreach (var s in x) sum += s * s;
        return x.Length == 0 ? 0 : sum / x.Length;
    }

    /// <summary>Mean power over 20 ms frames that are clearly not silence, so pauses do not dilute it.</summary>
    private static double VoicedPower(float[] x)
    {
        const int frame = 320;
        var powers = new List<double>();
        for (int i = 0; i + frame <= x.Length; i += frame)
        {
            double sum = 0;
            for (int j = i; j < i + frame; j++) sum += x[j] * x[j];
            powers.Add(sum / frame);
        }
        if (powers.Count == 0) return 0;
        double max = powers.Max();
        var voiced = powers.Where(p => p > max * 0.01).ToList();
        return voiced.Count == 0 ? 0 : voiced.Average();
    }
}
