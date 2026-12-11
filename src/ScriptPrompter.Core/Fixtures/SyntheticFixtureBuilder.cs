using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Fixtures;

/// <summary>A stretch of continuous speech: one script line, or one ad-lib, with the silence before it.</summary>
/// <param name="PauseBefore">Extra silence before this segment, in seconds.</param>
/// <param name="Words">
/// Normalised words with the script token each reads (null for ad-libs), and the form to pronounce
/// (the source word when it has an apostrophe, such as "don't", otherwise the normalised word).
/// </param>
public sealed record SpeechSegment(double PauseBefore, IReadOnlyList<(string Text, int? ScriptIndex, string Spoken)> Words);

/// <summary>
/// Builds labelled "what the speaker said" timelines without audio: read a range of the
/// script, ad-lib, pause, skip or go back. Used for synthetic fixtures and unit tests until
/// real recordings exist. Timing is simple but deterministic.
/// </summary>
public sealed class SyntheticFixtureBuilder
{
    private readonly ScriptDocument _doc;
    private readonly List<SpokenWord> _words = [];
    private readonly List<SpeechSegment> _segments = [];
    private double _pendingPause;
    private readonly Random _rng;
    private readonly double _secondsPerWord;
    private double _time;

    /// <param name="doc">The parsed script.</param>
    /// <param name="wordsPerMinute">Speaking rate; 150 is typical presenting pace.</param>
    /// <param name="seed">Seed for small timing variations.</param>
    /// <param name="startTime">Silence before the first word.</param>
    public SyntheticFixtureBuilder(ScriptDocument doc, double wordsPerMinute = 150, int seed = 1, double startTime = 1.0)
    {
        _doc = doc;
        _rng = new Random(seed);
        _secondsPerWord = 60.0 / wordsPerMinute;
        _time = startTime;
    }

    public IReadOnlyList<SpokenWord> Words => _words;

    /// <summary>The same speech as segments, for rendering real audio (text to speech).</summary>
    public IReadOnlyList<SpeechSegment> Segments => _segments;

    /// <summary>Reads script tokens <paramref name="from"/> to <paramref name="to"/> inclusive, with a short breath at line ends.</summary>
    public SyntheticFixtureBuilder Read(int from, int to)
    {
        to = Math.Min(to, _doc.Tokens.Count - 1);
        var segment = new List<(string, int?, string)>();
        for (int i = from; i <= to; i++)
        {
            var token = _doc.Tokens[i];
            Say(token.Text, i);
            segment.Add((token.Text, i, SpokenForm(token)));
            bool lineEnd = i + 1 < _doc.Tokens.Count && _doc.Tokens[i + 1].LineIndex != token.LineIndex;
            if (lineEnd || i == to)
            {
                AddSegment(segment);
                segment = [];
            }
            if (lineEnd) _time += 0.25 + _rng.NextDouble() * 0.15;
        }
        return this;
    }

    /// <summary>Reads to the end of the script.</summary>
    public SyntheticFixtureBuilder ReadToEnd(int from) => Read(from, _doc.Tokens.Count - 1);

    /// <summary>Says words that are not in the script.</summary>
    public SyntheticFixtureBuilder AdLib(string text)
    {
        var segment = new List<(string, int?, string)>();
        foreach (var word in TextNormalizer.Tokenize(text))
        {
            Say(word, null);
            segment.Add((word, null, word));
        }
        AddSegment(segment);
        _time += 0.2;
        return this;
    }

    /// <summary>Silence.</summary>
    public SyntheticFixtureBuilder Pause(double seconds)
    {
        _time += seconds;
        _pendingPause += seconds;
        return this;
    }

    /// <summary>First token index of a display line (for readable fixture definitions).</summary>
    public int LineStart(int lineIndex) => _doc.Tokens.First(t => t.LineIndex >= lineIndex).Index;

    /// <summary>Last token index of a display line.</summary>
    public int LineEnd(int lineIndex) => _doc.Tokens.Last(t => t.LineIndex <= lineIndex).Index;

    private string SpokenForm(ScriptToken token)
    {
        var raw = _doc.Lines[token.LineIndex].Text.Substring(token.CharStart, token.CharLength).Replace('’', '\'');
        return raw.Contains('\'') && TextNormalizer.NormalizeWord(raw).Count == 1 ? raw.ToLowerInvariant() : token.Text;
    }

    private void AddSegment(List<(string, int?, string)> words)
    {
        if (words.Count == 0) return;
        _segments.Add(new SpeechSegment(_pendingPause, words));
        _pendingPause = 0;
    }

    private void Say(string word, int? scriptIndex)
    {
        double duration = _secondsPerWord * (0.55 + 0.06 * word.Length) * (0.9 + _rng.NextDouble() * 0.2);
        _words.Add(new SpokenWord(word, Math.Round(_time, 3), Math.Round(_time + duration, 3), scriptIndex));
        _time += duration + 0.04 + _rng.NextDouble() * 0.04;
    }
}
