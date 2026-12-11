using ScriptPrompter.Speech;

namespace ScriptPrompter.Speech.Tests;

public class SherpaTokenTests
{
    [Fact]
    public void Joins_bpe_tokens_into_normalised_words_with_times()
    {
        string[] tokens = ["▁GOOD", "▁EVEN", "ING", "▁EVERY", "ONE"];
        float[] times = [0.0f, 0.4f, 0.6f, 0.9f, 1.1f];

        var words = SherpaRecognizer.ToWords(tokens, times, offset: 10.0, now: 11.5);

        Assert.Equal(["good", "evening", "everyone"], words.Select(w => w.Text));
        Assert.Equal(10.4, words[1].Start, 3);
        Assert.Equal(10.9, words[1].End, 3);
        Assert.Equal(11.5, words[2].End, 3);
    }

    [Fact]
    public void Handles_no_tokens() => Assert.Empty(SherpaRecognizer.ToWords([], [], 0, 0));
}

public class WavFileTests
{
    [Fact]
    public void Round_trips_mono_16_bit()
    {
        var path = Path.Combine(Path.GetTempPath(), $"sp-{Guid.NewGuid():N}.wav");
        try
        {
            var samples = Enumerable.Range(0, 1600).Select(i => (float)Math.Sin(i / 10.0) * 0.5f).ToArray();
            WavFile.WriteMono16(path, samples, 16000);
            var read = WavFile.ReadMono16k(path);
            Assert.Equal(samples.Length, read.Length);
            Assert.All(samples.Zip(read), p => Assert.True(Math.Abs(p.First - p.Second) < 1e-4));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Resamples_to_the_new_rate()
    {
        var samples = new float[48000];
        Assert.Equal(16000, WavFile.Resample(samples, 48000, 16000).Length);
    }
}
