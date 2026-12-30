using ActualLab.Rpc;

namespace ActualLab.Fusion.Tests.TypeScriptRpc;

public class TypeScriptTestService : ITypeScriptTestService
{
    private static int _slowEchoInvocationCount;

    private readonly ConcurrentDictionary<string, PushedStream> _pushedStreams = new(StringComparer.Ordinal);

    public Task<int> Add(int a, int b)
        => Task.FromResult(a + b);

    public Task<int> Add(int a, int b, int c)
        => Task.FromResult(a + b + c);

    public Task<string> Greet(string name)
        => Task.FromResult($"Hello, {name}!");

    public Task<bool> Negate(bool value)
        => Task.FromResult(!value);

    public Task<double> Divide(double a, double b)
        => Task.FromResult(a / b);

    public Task<string?> Echo(string? message)
        => Task.FromResult(message);

    public Task<string> Throw(string message)
        => throw new InvalidOperationException(message);

    public async Task<string> SlowEcho(string marker, int delayMs)
    {
        // Increment BEFORE the await so the client can observe the invocation
        // count before the handler returns.
        Interlocked.Increment(ref _slowEchoInvocationCount);
        await Task.Delay(delayMs).ConfigureAwait(false);
        return marker;
    }

    public Task<int> GetSlowEchoInvocationCount()
        => Task.FromResult(Volatile.Read(ref _slowEchoInvocationCount));

    public Task ResetSlowEchoCounter()
    {
        Volatile.Write(ref _slowEchoInvocationCount, 0);
        return Task.CompletedTask;
    }

    public Task<RpcStream<int>> StreamThenThrow(int count, bool isRealTime)
        => Task.FromResult(new RpcStream<int>(EnumerateThenThrow(count)) { IsRealTime = isRealTime });

    public Task<RpcStream<int>> StreamPushed(string key)
        => Task.FromResult(new RpcStream<int>(GetPushedStream(key).Read()));

    public Task PushToStream(string key, int[] items, int delayMs)
    {
        // Doesn't wait, so the caller can disconnect before the items are pushed
        _ = Push();
        return Task.CompletedTask;

        async Task Push() {
            await Task.Delay(delayMs).ConfigureAwait(false);
            foreach (var item in items)
                GetPushedStream(key).Items.Writer.TryWrite(item);
        }
    }

    public Task<bool> IsPushedStreamStopped(string key)
        => Task.FromResult(GetPushedStream(key).IsStopped);

    public async Task<string> ConsumeStream(RpcStream<int> stream, int delayMs)
    {
        var items = new List<int>();
        var error = "";
        try {
            await foreach (var item in stream.ConfigureAwait(false)) {
                items.Add(item);
                if (delayMs > 0)
                    await Task.Delay(delayMs).ConfigureAwait(false);
            }
        }
        catch (Exception e) {
            error = e.Message;
        }
        return $"{items.ToDelimitedString(",")}|{error}";
    }

    // Private methods

    private PushedStream GetPushedStream(string key)
        => _pushedStreams.GetOrAdd(key, static _ => new PushedStream());

    private static async IAsyncEnumerable<int> EnumerateThenThrow(int count)
    {
        for (var i = 0; i < count; i++)
            yield return i;

        await Task.Delay(20).ConfigureAwait(false);
        throw new InvalidOperationException("The source failed.");
    }

    // Nested types

    private sealed class PushedStream
    {
        private bool _isStopped;

        public Channel<int> Items { get; } = Channel.CreateUnbounded<int>();
        public bool IsStopped => Volatile.Read(ref _isStopped);

        public async IAsyncEnumerable<int> Read([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try {
                while (true)
                    yield return await Items.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            finally {
                Volatile.Write(ref _isStopped, true);
            }
        }
    }
}
