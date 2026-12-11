using System.Threading.Channels;
using ScriptPrompter.Core.Alignment;
using ScriptPrompter.Core.Recognition;
using ScriptPrompter.Core.Script;

namespace ScriptPrompter.Core.Tracking;

/// <summary>
/// Runs live tracking: audio in from any source, through the recogniser, into the aligner,
/// position updates out. Audio is queued and processed on a background task so the capture
/// callback never blocks. Thread-safe: <see cref="Seek"/> may be called from the UI thread.
/// <see cref="PositionChanged"/> is raised on the background task; marshal to the UI yourself.
/// </summary>
public sealed class TrackingSession : IAsyncDisposable
{
    private readonly IRecognizer _recognizer;
    private readonly AlignerOptions? _options;
    private StreamingAligner _aligner;
    private readonly Channel<float[]> _audio = Channel.CreateBounded<float[]>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly object _gate = new();
    private readonly Task _worker;
    private volatile bool _listening;

    public TrackingSession(ScriptDocument script, IRecognizer recognizer, AlignerOptions? options = null)
    {
        Script = script;
        _options = options;
        _recognizer = recognizer;
        _aligner = new StreamingAligner(script, options);
        _recognizer.Recognized += OnRecognized;
        _worker = Task.Run(ProcessAudioAsync);
    }

    public ScriptDocument Script { get; private set; }

    /// <summary>Raised whenever the position or tracking state changes.</summary>
    public event EventHandler<AlignmentUpdate>? PositionChanged;

    /// <summary>Raised for every recogniser update, for a "what it heard" display.</summary>
    public event EventHandler<RecognitionEvent>? Heard;

    /// <summary>Current position (last script token said, -1 before the first).</summary>
    public int Position
    {
        get { lock (_gate) return _aligner.Position; }
    }

    /// <summary>When false, incoming audio is dropped and the position stays put (the speaker pressed pause).</summary>
    public bool IsListening
    {
        get => _listening;
        set => _listening = value;
    }

    /// <summary>Feeds 16 kHz mono samples. Safe to call from an audio capture thread; never blocks.</summary>
    public void AddSamples(ReadOnlySpan<float> samples)
    {
        if (!_listening || samples.IsEmpty) return;
        _audio.Writer.TryWrite(samples.ToArray());
    }

    /// <summary>Manual jump (click a line, arrow keys). Tracking continues from here.</summary>
    public void Seek(int position)
    {
        AlignmentUpdate update;
        lock (_gate)
        {
            _aligner.Reset(position);
            update = new AlignmentUpdate(_aligner.Position, _aligner.State, IsTentative: false);
        }
        PositionChanged?.Invoke(this, update);
    }

    /// <summary>
    /// Swaps in an edited script without reloading the recogniser, carrying on from
    /// <paramref name="position"/> (a position in the new script; see <c>ScriptEditor.MapPosition</c>).
    /// </summary>
    public void ReplaceScript(ScriptDocument script, int position)
    {
        AlignmentUpdate update;
        lock (_gate)
        {
            Script = script;
            _aligner = new StreamingAligner(script, _options);
            _aligner.Reset(position);
            update = new AlignmentUpdate(_aligner.Position, _aligner.State, IsTentative: false);
        }
        PositionChanged?.Invoke(this, update);
    }

    /// <summary>Moves to the start of a display line (the position just before its first word).</summary>
    public void SeekToLine(int lineIndex)
    {
        var first = Script.Tokens.FirstOrDefault(t => t.LineIndex >= lineIndex);
        Seek(first is null ? Script.Tokens.Count - 1 : first.Index - 1);
    }

    private async Task ProcessAudioAsync()
    {
        await foreach (var chunk in _audio.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                _recognizer.AcceptSamples(chunk);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                // A bad chunk must not stop tracking; the next one is processed normally.
            }
        }
    }

    private void OnRecognized(object? sender, RecognitionEvent e)
    {
        Heard?.Invoke(this, e);
        AlignmentUpdate update;
        int before;
        TrackingState stateBefore;
        lock (_gate)
        {
            before = _aligner.Position;
            stateBefore = _aligner.State;
            update = _aligner.Process(e);
        }
        if (update.Position != before || update.State != stateBefore) PositionChanged?.Invoke(this, update);
    }

    public async ValueTask DisposeAsync()
    {
        _listening = false;
        _audio.Writer.TryComplete();
        await _worker.ConfigureAwait(false);
        _recognizer.Recognized -= OnRecognized;
        await _recognizer.DisposeAsync().ConfigureAwait(false);
    }
}
