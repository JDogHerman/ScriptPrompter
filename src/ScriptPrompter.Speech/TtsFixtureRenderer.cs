using ScriptPrompter.Core.Fixtures;
using SherpaOnnx;

namespace ScriptPrompter.Speech;

/// <summary>
/// Turns a synthetic speech plan into real audio with an offline text-to-speech voice
/// (sherpa-onnx VITS/Piper), so the whole chain (audio, recogniser, aligner) can be tested
/// before any human recordings exist.
/// <para>
/// Each segment (a script line or an ad-lib) is synthesised on its own, so segment start and
/// end times are exact. Word times inside a segment are estimated in proportion to word length,
/// so they are approximate (typically within 0.2 s); lag figures from these fixtures carry that error.
/// </para>
/// </summary>
public sealed class TtsFixtureRenderer : IDisposable
{
    private const float SilenceLevel = 0.01f;
    private const double GapBetweenSegments = 0.35;
    private readonly List<OfflineTts> _voices = [];
    private readonly List<int> _speakerIds = [];

    /// <param name="voiceDirectory">A sherpa-onnx VITS voice folder (model .onnx, tokens.txt, espeak-ng-data).</param>
    /// <param name="otherVoices">
    /// More voices, for scripts with several speakers (voice 1, 2, ...): a folder, or "folder@N" for
    /// speaker N of a multi-speaker model such as VCTK.
    /// </param>
    public TtsFixtureRenderer(string voiceDirectory, params string[] otherVoices)
    {
        VoiceName = "";
        foreach (var voice in otherVoices.Prepend(voiceDirectory))
        {
            int at = voice.LastIndexOf('@');
            string dir = at > 0 ? voice[..at] : voice;
            int sid = at > 0 ? int.Parse(voice[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture) : 0;
            _voices.Add(Load(dir));
            _speakerIds.Add(sid);
            VoiceName += (VoiceName.Length > 0 ? " + " : "") + Path.GetFileNameWithoutExtension(Directory.GetFiles(dir, "*.onnx")[0]) + (sid > 0 ? $"#{sid}" : "");
        }
    }

    /// <summary>Number of voices loaded.</summary>
    public int VoiceCount => _voices.Count;

    private static OfflineTts Load(string voiceDirectory)
    {
        var model = Directory.GetFiles(voiceDirectory, "*.onnx").FirstOrDefault()
            ?? throw new FileNotFoundException($"No .onnx voice in {voiceDirectory}");
        var config = new OfflineTtsConfig();
        config.Model.Vits.Model = model;
        config.Model.Vits.Tokens = Path.Combine(voiceDirectory, "tokens.txt");
        // Voices come with either a pronunciation lexicon or espeak-ng data.
        var lexicon = Path.Combine(voiceDirectory, "lexicon.txt");
        var espeak = Path.Combine(voiceDirectory, "espeak-ng-data");
        if (File.Exists(lexicon)) config.Model.Vits.Lexicon = lexicon;
        if (Directory.Exists(espeak)) config.Model.Vits.DataDir = espeak;
        config.Model.Vits.NoiseScale = 0.667f;
        config.Model.Vits.NoiseScaleW = 0.8f;
        config.Model.Vits.LengthScale = 1.0f;
        config.Model.NumThreads = 2;
        config.Model.Provider = "cpu";
        config.MaxNumSentences = 1;
        return new OfflineTts(config);
    }

    public string VoiceName { get; }

    /// <summary>Renders the segments to 16 kHz audio and returns it with the labelled word timings.</summary>
    /// <param name="segments">The speech plan from <see cref="SyntheticFixtureBuilder.Segments"/>.</param>
    /// <param name="speed">1 is the voice's natural pace; 1.25 is faster.</param>
    /// <param name="voiceOfSegment">Which voice reads each segment (0 is the first); null for the first voice throughout.</param>
    public (float[] Audio, IReadOnlyList<SpokenWord> Words) Render(IReadOnlyList<ScriptPrompter.Core.Fixtures.SpeechSegment> segments, float speed = 1.0f,
        IReadOnlyList<int>? voiceOfSegment = null)
    {
        var audio = new List<float>();
        var words = new List<SpokenWord>();
        double time = 1.0;
        AddSilence(audio, time);

        for (int si = 0; si < segments.Count; si++)
        {
            var segment = segments[si];
            int vi = (voiceOfSegment?[si] ?? 0) % _voices.Count;
            var tts = _voices[vi];
            if (segment.PauseBefore > 0)
            {
                AddSilence(audio, segment.PauseBefore);
                time += segment.PauseBefore;
            }

            var text = string.Join(' ', segment.Words.Select(w => w.Spoken));
            var generated = tts.Generate(text, speed, _speakerIds[vi]);
            if (generated.NumSamples == 0) throw new InvalidOperationException($"Text-to-speech produced no audio for: {text}");
            var voiced = Trim(WavFile.Resample(generated.Samples, generated.SampleRate, WavFile.SpeechSampleRate));
            generated.Dispose();
            double duration = (double)voiced.Length / WavFile.SpeechSampleRate;

            // Spread word times over the voiced span in proportion to word length.
            double totalWeight = segment.Words.Sum(w => w.Text.Length + 1.0);
            double t = time;
            foreach (var (word, index, _) in segment.Words)
            {
                double d = duration * (word.Length + 1.0) / totalWeight;
                words.Add(new SpokenWord(word, Math.Round(t, 3), Math.Round(t + d, 3), index));
                t += d;
            }

            audio.AddRange(voiced);
            time += duration;
            AddSilence(audio, GapBetweenSegments);
            time += GapBetweenSegments;
        }

        AddSilence(audio, 1.0);
        return (audio.ToArray(), words);
    }

    private static void AddSilence(List<float> audio, double seconds) =>
        audio.AddRange(new float[(int)(seconds * WavFile.SpeechSampleRate)]);

    private static float[] Trim(float[] samples)
    {
        int first = Array.FindIndex(samples, s => Math.Abs(s) > SilenceLevel);
        int last = Array.FindLastIndex(samples, s => Math.Abs(s) > SilenceLevel);
        return first < 0 ? [] : samples[first..(last + 1)];
    }

    public void Dispose()
    {
        foreach (var v in _voices) v.Dispose();
    }
}
