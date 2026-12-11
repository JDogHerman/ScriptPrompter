using ScriptPrompter.Core.Fixtures;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Recognition;

/// <summary>Error and timing model for <see cref="FakeRecognizer"/>.</summary>
public sealed record FakeRecognizerOptions
{
    /// <summary>Seconds between a word ending and the engine reporting it.</summary>
    public double Latency { get; init; } = 0.3;

    /// <summary>Chance a word is reported as a different word.</summary>
    public double SubstitutionRate { get; init; }

    /// <summary>Chance a word is not reported at all.</summary>
    public double DeletionRate { get; init; }

    /// <summary>Chance an extra short word is reported after a word.</summary>
    public double InsertionRate { get; init; }

    /// <summary>A silence longer than this ends an utterance and produces a final result.</summary>
    public double UtteranceGap { get; init; } = 0.6;

    /// <summary>Longest utterance before the engine forces a final result, as streaming engines do.</summary>
    public double MaxUtterance { get; init; } = 10.0;

    /// <summary>Extra delay before a final result, after the last partial.</summary>
    public double FinalDelay { get; init; } = 0.2;

    /// <summary>Emit growing partial hypotheses (like a streaming engine) as well as finals.</summary>
    public bool EmitPartials { get; init; } = true;

    public int Seed { get; init; } = 1;

    public override string ToString() =>
        $"latency {Latency:0.00}s, sub {SubstitutionRate:P0}, del {DeletionRate:P0}, ins {InsertionRate:P0}, seed {Seed}";
}

/// <summary>
/// Stands in for a speech engine: turns a fixture's labelled spoken words into the
/// recogniser events a streaming engine would emit, with controllable latency and errors.
/// Lets the aligner and the evaluation harness be tested without audio or models.
/// </summary>
public sealed class FakeRecognizer
{
    private static readonly string[] Confusions =
    [
        "a", "the", "and", "in", "on", "it", "that", "but", "so", "uh", "um", "well", "yeah", "then", "this",
        "there", "were", "would", "her", "him", "for", "to", "of", "at", "as", "or", "be", "by", "we", "you",
    ];

    private readonly FakeRecognizerOptions _options;

    public FakeRecognizer(FakeRecognizerOptions? options = null)
    {
        _options = options ?? new FakeRecognizerOptions();
    }

    public IReadOnlyList<RecognitionEvent> Generate(Fixture fixture) => Generate(fixture.Words);

    public IReadOnlyList<RecognitionEvent> Generate(IReadOnlyList<SpokenWord> spoken)
    {
        var rng = new Random(_options.Seed);
        var events = new List<RecognitionEvent>();
        var utterance = new List<RecognizedWord>();
        double lastEnd = double.NegativeInfinity;

        void Finish()
        {
            if (utterance.Count == 0) return;
            events.Add(new RecognitionEvent(utterance[^1].End + _options.Latency + _options.FinalDelay, utterance.ToList(), true));
            utterance.Clear();
        }

        foreach (var word in spoken)
        {
            if (word.Start - lastEnd > _options.UtteranceGap
                || (utterance.Count > 0 && word.End - utterance[0].Start > _options.MaxUtterance))
            {
                Finish();
            }
            lastEnd = word.End;

            foreach (var text in TextNormalizer.Tokenize(word.Text))
            {
                if (rng.NextDouble() < _options.DeletionRate) continue;

                var heard = rng.NextDouble() < _options.SubstitutionRate ? Substitute(text, rng) : text;
                utterance.Add(new RecognizedWord(heard, word.Start, word.End));

                if (rng.NextDouble() < _options.InsertionRate)
                {
                    utterance.Add(new RecognizedWord(Confusions[rng.Next(Confusions.Length)], word.End, word.End));
                }

                if (_options.EmitPartials)
                {
                    events.Add(new RecognitionEvent(word.End + _options.Latency, utterance.ToList(), false));
                }
            }
        }
        Finish();

        // Finals can land after the next utterance's first partial; keep events in time order.
        return events.OrderBy(e => e.Time).ThenBy(e => e.IsFinal ? 0 : 1).ToList();
    }

    private static string Substitute(string word, Random rng)
    {
        // Half the time a near miss (one letter changed or dropped), otherwise an unrelated common word.
        if (word.Length > 3 && rng.NextDouble() < 0.5)
        {
            int i = rng.Next(word.Length);
            return rng.NextDouble() < 0.5
                ? word.Remove(i, 1)
                : word[..i] + (char)('a' + rng.Next(26)) + word[(i + 1)..];
        }
        return Confusions[rng.Next(Confusions.Length)];
    }
}
