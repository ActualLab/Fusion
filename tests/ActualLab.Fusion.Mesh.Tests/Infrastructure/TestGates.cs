namespace ActualLab.Fusion.Mesh.Tests;

/// <summary>
/// Named gates of a node: a call passing a closed gate parks until the gate opens,
/// so a test can hold a call in flight at a known point.
/// </summary>
public sealed class TestGates
{
    private readonly ConcurrentDictionary<string, TestGate> _gates = new(StringComparer.Ordinal);

    public TestGate this[string name] => _gates.GetOrAdd(name, static _ => new TestGate());
}

public sealed class TestGate
{
    private readonly TaskCompletionSource<Unit> _whenOpen = TaskCompletionSourceExt.New<Unit>();
    private int _enteredCount;
    private int _passedCount;

    public AsyncState<int> Entered { get; private set; } = new(0);
    public int EnteredCount => Volatile.Read(ref _enteredCount);
    public int PassedCount => Volatile.Read(ref _passedCount);
    public bool IsOpen => _whenOpen.Task.IsCompleted;

    public void Open()
        => _whenOpen.TrySetResult(default);

    public async Task Pass(CancellationToken cancellationToken)
    {
        var count = Interlocked.Increment(ref _enteredCount);
        lock (this)
            Entered = Entered.SetNext(count);
        await _whenOpen.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _passedCount);
    }

    public Task WhenEntered(int count = 1, CancellationToken cancellationToken = default)
        => Entered.When(x => x >= count, cancellationToken);
}
