using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Alignment;

/// <summary>How sure the tracker is about its position.</summary>
public enum TrackingState
{
    /// <summary>No script words heard yet.</summary>
    Waiting,

    /// <summary>Recent words match the script at the current position.</summary>
    Locked,

    /// <summary>The speaker is pausing for words that do not match (ad-lib); position is held.</summary>
    OffScript,

    /// <summary>Off script for a long time; the whole script is being searched.</summary>
    Searching,
}

/// <summary>Tunable thresholds. Defaults are a starting point for M1 tuning against fixtures.</summary>
public sealed record AlignerOptions
{
    /// <summary>Script words behind the position that a jump back may land on without a global search.</summary>
    public int WindowBack { get; init; } = 30;

    /// <summary>Script words ahead of the position searched on every heard word.</summary>
    public int WindowAhead { get; init; } = 150;

    /// <summary>Heard words since the last accepted move that are kept for alignment.</summary>
    public int MaxEvidenceWords { get; init; } = 12;

    /// <summary>New matched words needed to resume after an ad-lib (2 or more unmatched words).</summary>
    public int ResumeMatches { get; init; } = 2;

    /// <summary>Matched words needed for a jump of 4 to 20 words in either direction.</summary>
    public int NearJumpMatches { get; init; } = 3;

    /// <summary>Matched words needed for a jump of more than 20 words inside the window.</summary>
    public int FarJumpMatches { get; init; } = 4;

    /// <summary>Matched words needed to re-lock anywhere in the script after being lost.</summary>
    public int GlobalMatches { get; init; } = 5;

    /// <summary>Unmatched heard words in a row before the state shows <see cref="TrackingState.OffScript"/>.</summary>
    public int OffScriptAfter { get; init; } = 2;

    /// <summary>Unmatched heard words in a row before the whole script is searched.</summary>
    public int SearchAfter { get; init; } = 3;

    /// <summary>Longest run of unmatched words after which one distinctive next word is enough to resume.</summary>
    public int ShortAdLibWords { get; init; } = 10;

    /// <summary>Silence between heard words (seconds) that counts as a pause.</summary>
    public double PauseGap { get; init; } = 1.0;

    /// <summary>
    /// After a pause, how far ahead (in words) two matched words may resume, because recognisers
    /// often drop the first word or two after silence.
    /// </summary>
    public int PauseResumeReach { get; init; } = 6;

    /// <summary>Letters of a still-growing word needed to treat it as the start of the next script word.</summary>
    public int MinPrefixLetters { get; init; } = 3;

    /// <summary>Unmatched heard words in a row before the state shows <see cref="TrackingState.Searching"/>.</summary>
    public int SearchingStateAfter { get; init; } = 15;
}

/// <summary>
/// The core tracker: feeds heard words one at a time and moves the script position only
/// when there is enough evidence. Unmatched words (ad-libs, filler) never move it.
/// Deterministic and allocation-light, so it can be unit tested with plain word lists.
/// </summary>
public sealed class WordAligner
{
    private readonly IReadOnlyList<ScriptToken> _script;
    private readonly AlignerOptions _options;
    private readonly List<string> _evidence = []; // heard words since the last accepted move
    private double? _lastHeardStart;
    private bool _resumingAfterPause;

    public WordAligner(ScriptDocument script, AlignerOptions? options = null)
        : this(script.Tokens, options ?? new AlignerOptions())
    {
    }

    private WordAligner(IReadOnlyList<ScriptToken> script, AlignerOptions options)
    {
        _script = script;
        _options = options;
    }

    /// <summary>Index of the last script token the speaker has said; -1 before the first word.</summary>
    public int Position { get; private set; } = -1;

    public TrackingState State { get; private set; } = TrackingState.Waiting;

    /// <summary>Number of accepted moves backwards (the speaker went back) since creation.</summary>
    public int BackwardJumps { get; private set; }

    /// <summary>Heard words in a row that did not match the script.</summary>
    public int UnmatchedRun { get; private set; }

    /// <summary>Copies the full state, used to try partial hypotheses without committing them.</summary>
    public WordAligner Clone()
    {
        var copy = new WordAligner(_script, _options)
        {
            Position = Position,
            State = State,
            UnmatchedRun = UnmatchedRun,
            BackwardJumps = BackwardJumps,
            _lastHeardStart = _lastHeardStart,
            _resumingAfterPause = _resumingAfterPause,
        };
        copy._evidence.AddRange(_evidence);
        return copy;
    }

    /// <summary>Manual jump: the speaker or operator put the position here.</summary>
    public void Reset(int position)
    {
        Position = Math.Clamp(position, -1, _script.Count - 1);
        _evidence.Clear();
        UnmatchedRun = 0;
        State = Position < 0 ? TrackingState.Waiting : TrackingState.Locked;
    }

    /// <summary>
    /// Processes one heard (normalised) word. Returns true if the position moved.
    /// </summary>
    /// <param name="word">The normalised word.</param>
    /// <param name="start">When the word began (seconds), if known. A gap of a second or more since the
    /// previous word marks a resume after a pause, when recognisers often drop the first word or two.</param>
    public bool Accept(string word, double? start = null)
    {
        if (_script.Count == 0 || word.Length == 0) return false;

        if (start is double t)
        {
            if (_lastHeardStart is double prev && t - prev >= _options.PauseGap) _resumingAfterPause = true;
            _lastHeardStart = t;
        }

        _evidence.Add(word);
        if (_evidence.Count > _options.MaxEvidenceWords) _evidence.RemoveAt(0);

        int best = FindBestCandidate(Math.Max(0, Position - _options.WindowBack),
            Math.Min(_script.Count - 1, Position + _options.WindowAhead), global: false);

        if (best < 0) best = FindJoinedMatch();

        if (best < 0 && UnmatchedRun + 1 >= _options.SearchAfter)
        {
            best = FindBestCandidate(0, _script.Count - 1, global: true);
        }

        if (best >= 0)
        {
            _resumingAfterPause = false;
            if (best < Position) BackwardJumps++;
            Position = best;
            UnmatchedRun = 0;
            _evidence.Clear();
            State = TrackingState.Locked;
            return true;
        }

        UnmatchedRun++;
        if (State != TrackingState.Waiting)
        {
            if (UnmatchedRun >= _options.SearchingStateAfter) State = TrackingState.Searching;
            else if (UnmatchedRun >= _options.OffScriptAfter) State = TrackingState.OffScript;
        }
        return false;
    }

    /// <summary>
    /// True when <paramref name="partial"/>, the word the recogniser is still hearing, is the start of
    /// the next script word and the speaker was on script just before it ("kitch" for "kitchen").
    /// Lets a partial result move the view a word early; the final result confirms or corrects it.
    /// </summary>
    public bool StartsNextWord(string partial)
    {
        if (Position < 0 || Position + 1 >= _script.Count || UnmatchedRun != 1) return false;
        if (_evidence.Count == 0 || _evidence[^1] != partial) return false;
        string next = _script[Position + 1].Text;
        return partial.Length >= _options.MinPrefixLetters && next.Length > partial.Length
            && next.StartsWith(partial, StringComparison.Ordinal);
    }

    private int FindBestCandidate(int from, int to, bool global)
    {
        string last = _evidence[^1];
        int bestIndex = -1;
        double bestCost = double.MaxValue;
        double bestScore = double.NegativeInfinity;

        for (int j = from; j <= to; j++)
        {
            int d = j - Position;
            if (d == 0) continue; // repeating the current word never moves
            if (!WordSimilarity.IsMatch(last, _script[j].Text)) continue;

            int required = global ? _options.GlobalMatches : RequiredMatches(d);
            if (required > _evidence.Count) continue;

            // Near the current position every matched word counts; for jumps, common short words
            // ("a", "of", "that") count half, so ad-libs full of them cannot fake a jump.
            int nearLimit = _resumingAfterPause ? _options.PauseResumeReach : 3;
            var (score, matches) = AlignAnchored(j, weighted: global || d < 1 || d > nearLimit);
            if (matches < required) continue;

            // The better alignment wins; between similar ones (repeated phrases) the nearest does,
            // with backward moves counting double.
            double cost = d > 0 ? d : -2.0 * d;
            bool clearlyBetter = score > bestScore + 0.5;
            bool similar = Math.Abs(score - bestScore) <= 0.5;
            if (bestIndex < 0 || clearlyBetter || (similar && cost < bestCost))
            {
                bestScore = Math.Max(score, bestScore);
                bestCost = cost;
                bestIndex = j;
            }
        }
        return bestIndex;
    }

    /// <summary>
    /// Recognisers often merge or split words ("hold the lighthole" for "light hold", "to night" for
    /// "tonight"). Just ahead of the position, try the heard word against two script words joined,
    /// and the last two heard words joined against one script word. Skipped script words must be
    /// covered by unmatched heard words, so this cannot jump.
    /// </summary>
    private const double JoinedThreshold = 0.85;

    private int FindJoinedMatch()
    {
        if (Position < 0 && State == TrackingState.Waiting) return -1;
        string word = _evidence[^1];
        for (int j = Position + 1; j <= Math.Min(Position + 3, _script.Count - 2); j++)
        {
            if (j - Position - 1 > UnmatchedRun) break;
            if (WordSimilarity.SpellingScore(word, _script[j].Text + _script[j + 1].Text) >= JoinedThreshold) return j + 1;
        }
        if (_evidence.Count >= 2 && UnmatchedRun >= 1)
        {
            string joined = _evidence[^2] + word;
            for (int j = Position + 1; j <= Math.Min(Position + 3, _script.Count - 1); j++)
            {
                if (j - Position - 1 > UnmatchedRun - 1) break;
                // The joined form must beat the last word on its own ("of dinner" is not "dinner").
                if (WordSimilarity.SpellingScore(joined, _script[j].Text) >= JoinedThreshold
                    && !WordSimilarity.IsMatch(word, _script[j].Text)) return j;
            }
        }
        return -1;
    }

    private int RequiredMatches(int d)
    {
        if (Position < 0)
        {
            // Starting: the first three words of the script need little evidence, anywhere else needs more.
            return d <= 3 ? 1 : _options.NearJumpMatches;
        }
        if (_resumingAfterPause && d >= 2 && d <= _options.PauseResumeReach
            && UnmatchedRun <= 2 && IsDistinctive(_script[Position + d].Text) && _script[Position + d].Text.Length >= 6)
        {
            return 1; // the opening words after a pause were lost but a long, rare script word came through
        }
        if (_resumingAfterPause && d >= 4 && d <= _options.PauseResumeReach)
        {
            return _options.ResumeMatches; // words dropped at the start of speech after a pause
        }
        if (d is >= 1 and <= 3)
        {
            if (d == 1 && UnmatchedRun == 0) return 1;                         // the next word
            // Back on script after a filler or short ad-lib. After a long ad-lib the speaker may well
            // use script words in passing, so two matches are needed.
            if (d == 1 && UnmatchedRun <= _options.ShortAdLibWords && IsDistinctive(_script[Position + 1].Text)) return 1;
            if (UnmatchedRun == d - 1 && UnmatchedRun <= 2) return 1; // lockstep: words were mis-heard
            return _options.ResumeMatches;
        }
        int distance = Math.Abs(d);
        return distance <= 20 ? _options.NearJumpMatches : _options.FarJumpMatches;
    }

    /// <summary>A word unlikely to turn up by chance in an ad-lib: not a common word, four letters or more.</summary>
    private static bool IsDistinctive(string word) => word.Length >= 4 && !CommonWords.Contains(word);

    private double Weight(int scriptIndex, bool weighted) =>
        weighted && CommonWords.Contains(_script[scriptIndex].Text) ? 0.5 : 1.0;

    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "and", "or", "but", "so", "of", "to", "in", "on", "at", "for", "by", "with", "from",
        "as", "is", "it", "its", "be", "was", "were", "are", "am", "i", "you", "he", "she", "we", "they", "me",
        "him", "her", "us", "them", "my", "your", "our", "their", "this", "that", "these", "those", "there",
        "then", "if", "not", "no", "do", "did", "have", "has", "had", "will", "would", "can", "just", "all",
    };

    /// <summary>
    /// Aligns the evidence words against the script ending at <paramref name="end"/>, with both
    /// sequences anchored at their last word and the start left free (Smith-Waterman run backwards).
    /// Returns the path score and the matched word pairs on it, optionally weighted (common words count half).
    /// </summary>
    private (double Score, double Matches) AlignAnchored(int end, bool weighted)
    {
        const double match = 2.0, mismatch = -1.0, gap = -1.5;
        int h = _evidence.Count;
        int s = Math.Min(end + 1, h + 6);

        // X[i] = i-th heard word from the end, Y[j] = j-th script word back from 'end'.
        var score = new double[h, s];
        var count = new double[h, s];
        double bestScore = match;
        double bestCount = Weight(end, weighted);

        for (int i = 0; i < h; i++)
        {
            for (int j = 0; j < s; j++)
            {
                if (i == 0 && j == 0)
                {
                    score[0, 0] = match; // anchor; the caller checked these two words match
                    count[0, 0] = Weight(end, weighted);
                    continue;
                }

                double best = double.NegativeInfinity;
                double bestC = 0;
                if (i > 0 && j > 0)
                {
                    bool isMatch = WordSimilarity.IsMatch(_evidence[h - 1 - i], _script[end - j].Text);
                    double v = score[i - 1, j - 1] + (isMatch ? match : mismatch);
                    if (v > best) { best = v; bestC = count[i - 1, j - 1] + (isMatch ? Weight(end - j, weighted) : 0); }
                }
                if (i > 0 && score[i - 1, j] + gap > best) { best = score[i - 1, j] + gap; bestC = count[i - 1, j]; }
                if (j > 0 && score[i, j - 1] + gap > best) { best = score[i, j - 1] + gap; bestC = count[i, j - 1]; }

                score[i, j] = best;
                count[i, j] = bestC;
                if (best > bestScore || (best == bestScore && bestC > bestCount))
                {
                    bestScore = best;
                    bestCount = bestC;
                }
            }
        }
        return (bestScore, bestCount);
    }
}
