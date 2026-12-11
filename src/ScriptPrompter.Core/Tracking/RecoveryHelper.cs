using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tracking;

/// <summary>Why a place is offered.</summary>
public enum RecoveryReason
{
    /// <summary>The words just heard match the script here.</summary>
    Heard,
    /// <summary>The line after the last place the tracker was sure of.</summary>
    NextLine,
}

/// <summary>A place the speaker might be.</summary>
/// <param name="LineIndex">Display line to highlight.</param>
/// <param name="Position">Token position to jump to (the last word that matched, or just before the line).</param>
/// <param name="Score">How many recent words matched in order here.</param>
/// <param name="Reason">Why it is offered.</param>
public sealed record RecoveryCandidate(int LineIndex, int Position, int Score, RecoveryReason Reason);

/// <summary>
/// When the tracker has lost the place, suggests the few most likely places to jump to: where the
/// words just heard match the script, and the line after the last sure place. It only suggests; the
/// speaker (a glance, a click or a number key) or the tracker locking again decides. Nothing scrolls.
/// </summary>
public sealed class RecoveryHelper
{
    private readonly ScriptDocument _script;
    private readonly List<string> _committed = [];
    private IReadOnlyList<string> _partial = [];

    public RecoveryHelper(ScriptDocument script) => _script = script;

    /// <summary>How many of the most recent heard words are matched against the script.</summary>
    public int RecentWords { get; init; } = 8;

    /// <summary>Fewest in-order matches for a place to be offered on what was heard.</summary>
    public int MinScore { get; init; } = 2;

    /// <summary>Most places offered at once.</summary>
    public int MaxCandidates { get; init; } = 3;

    /// <summary>Feeds a recogniser update (partials replace each other; finals are kept).</summary>
    public void OnHeard(RecognitionEvent e)
    {
        var words = e.Words.Select(w => w.Text).Where(w => w.Length > 0).ToList();
        if (e.IsFinal)
        {
            _committed.AddRange(words);
            if (_committed.Count > 64) _committed.RemoveRange(0, _committed.Count - 64);
            _partial = [];
        }
        else
        {
            _partial = words;
        }
    }

    /// <summary>Forgets what was heard (after the place is found again or the speaker moves).</summary>
    public void Clear()
    {
        _committed.Clear();
        _partial = [];
    }

    /// <summary>The words currently being matched, oldest first.</summary>
    public IReadOnlyList<string> Recent() => _committed.Concat(_partial).TakeLast(RecentWords).ToList();

    /// <summary>The most likely places, best first. <paramref name="lastSure"/> is the last position the tracker was sure of.</summary>
    public IReadOnlyList<RecoveryCandidate> Candidates(int lastSure)
    {
        var heard = Recent();
        var tokens = _script.Tokens;
        var byLine = new Dictionary<int, RecoveryCandidate>();

        if (heard.Count >= MinScore)
        {
            int span = heard.Count * 2 + 2; // room for words the recogniser dropped or the speaker skipped
            for (int s = 0; s < tokens.Count; s++)
            {
                // Only start where the first heard word that can match does match: keeps this cheap.
                int h = 0;
                while (h < heard.Count && !WordSimilarity.IsMatch(heard[h], tokens[s].Text)) h++;
                if (h == heard.Count || h > heard.Count - MinScore) continue;

                int score = 1, last = s, t = s + 1;
                for (h++; h < heard.Count && t < tokens.Count && t <= s + span; h++)
                {
                    for (int u = t; u < tokens.Count && u <= s + span; u++)
                    {
                        if (WordSimilarity.IsMatch(heard[h], tokens[u].Text))
                        {
                            score++;
                            last = u;
                            t = u + 1;
                            break;
                        }
                    }
                }
                if (score < MinScore) continue;
                int line = tokens[last].LineIndex;
                // Prefer the better match on a line; among equals, the one nearest the last sure place.
                if (!byLine.TryGetValue(line, out var existing) || score > existing.Score
                    || (score == existing.Score && Math.Abs(last - lastSure) < Math.Abs(existing.Position - lastSure)))
                {
                    byLine[line] = new RecoveryCandidate(line, last, score, RecoveryReason.Heard);
                }
            }
        }

        var ranked = byLine.Values
            .OrderByDescending(c => c.Score)
            .ThenBy(c => Math.Abs(c.Position - lastSure))
            .Take(MaxCandidates)
            .ToList();

        // The line after the last sure place is always worth offering: it is where most speakers carry on.
        if (ranked.Count < MaxCandidates && tokens.Count > 0)
        {
            int afterSure = Math.Clamp(lastSure + 1, 0, tokens.Count - 1);
            int nextLine = tokens[afterSure].LineIndex;
            if (ranked.All(c => c.LineIndex != nextLine))
            {
                int before = tokens.First(t => t.LineIndex == nextLine).Index - 1;
                // If the last sure word was mid-line, carry on from it rather than from the line start.
                ranked.Add(new RecoveryCandidate(nextLine, Math.Max(before, Math.Min(lastSure, tokens.Count - 1)), 0, RecoveryReason.NextLine));
            }
        }
        return ranked;
    }
}
