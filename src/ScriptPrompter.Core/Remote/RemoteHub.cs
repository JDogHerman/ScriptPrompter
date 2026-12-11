namespace ScriptPrompter.Core.Remote;

/// <summary>
/// The meeting point between the prompter window and the phone remote. The window publishes
/// snapshots and handles <see cref="CommandReceived"/>; the server reads snapshots and waits for
/// changes. Thread-safe. <see cref="CommandReceived"/> is raised on a server thread: marshal it to
/// the UI yourself.
/// </summary>
public sealed class RemoteHub
{
    private readonly object _gate = new();
    private RemoteSnapshot _snapshot = RemoteSnapshot.Empty;
    private TaskCompletionSource _changed = NewSignal();

    public event EventHandler<RemoteCommand>? CommandReceived;

    public RemoteSnapshot Current
    {
        get { lock (_gate) return _snapshot; }
    }

    /// <summary>Stores a new snapshot and wakes waiting phones, unless nothing they show changed.</summary>
    public void Publish(RemoteSnapshot snapshot)
    {
        TaskCompletionSource toSignal;
        lock (_gate)
        {
            if (SameContent(_snapshot, snapshot)) return;
            _snapshot = snapshot with { Version = _snapshot.Version + 1 };
            toSignal = _changed;
            _changed = NewSignal();
        }
        toSignal.TrySetResult();
    }

    /// <summary>
    /// Returns the snapshot as soon as its version differs from <paramref name="knownVersion"/>, or the
    /// current one after <paramref name="timeout"/>. Lets the phone update the moment the place moves.
    /// </summary>
    public async Task<RemoteSnapshot> WaitForChangeAsync(long knownVersion, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Task signal;
        lock (_gate)
        {
            if (_snapshot.Version != knownVersion) return _snapshot;
            signal = _changed.Task;
        }
        try
        {
            await signal.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // No change: the phone gets the same snapshot and asks again.
        }
        return Current;
    }

    public void Send(RemoteCommand command) => CommandReceived?.Invoke(this, command);

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static bool SameContent(RemoteSnapshot a, RemoteSnapshot b) =>
        a with { Version = 0, Sections = [] } == b with { Version = 0, Sections = [] }
        && (ReferenceEquals(a.Sections, b.Sections) || a.Sections.SequenceEqual(b.Sections));
}
