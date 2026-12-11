using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Alignment;

/// <summary>Position after a recogniser event.</summary>
/// <param name="Position">Last script token the speaker has said (-1 before the first).</param>
/// <param name="State">Tracker confidence.</param>
/// <param name="IsTentative">True when based on a partial hypothesis that may still change.</param>
public readonly record struct AlignmentUpdate(int Position, TrackingState State, bool IsTentative);

/// <summary>
/// Wraps <see cref="WordAligner"/> for streaming recognisers. Partial hypotheses are tried on a
/// copy of the aligner, so the view can move as soon as words arrive; finals are committed.
/// A revised partial never pulls the shown position backwards; only a confirmed jump back does.
/// </summary>
public sealed class StreamingAligner
{
    private readonly WordAligner _committed;
    private int _shown = -1;

    public StreamingAligner(ScriptDocument script, AlignerOptions? options = null)
    {
        _committed = new WordAligner(script, options);
    }

    public int Position => _shown;

    public TrackingState State { get; private set; } = TrackingState.Waiting;

    public AlignmentUpdate Process(RecognitionEvent e)
    {
        var trial = e.IsFinal ? _committed : _committed.Clone();
        int backBefore = _committed.BackwardJumps;
        foreach (var word in e.Words)
        {
            trial.Accept(word.Text, word.Start);
        }

        int candidate = trial.Position;
        // The last word of a partial is often still being spoken ("kitch"); if it begins the next
        // script word, show that word now rather than waiting for the rest of it.
        if (!e.IsFinal && e.Words.Count > 0 && trial.StartsNextWord(e.Words[^1].Text)) candidate++;
        bool jumpedBack = trial.BackwardJumps > backBefore && candidate < _shown;
        if (e.IsFinal || candidate > _shown || jumpedBack)
        {
            _shown = candidate;
        }
        State = trial.State;
        return new AlignmentUpdate(_shown, State, !e.IsFinal);
    }

    /// <summary>Manual jump by the speaker (click a line, arrow keys).</summary>
    public void Reset(int position)
    {
        _committed.Reset(position);
        _shown = _committed.Position;
        State = _committed.State;
    }
}
