using ActualLab.Rpc;

namespace ActualLab.Fusion.Tests.TypeScriptRpc;

public interface ITypeScriptTestService : IRpcService
{
    Task<int> Add(int a, int b);
    Task<int> Add(int a, int b, int c);
    Task<string> Greet(string name);
    Task<bool> Negate(bool value);
    Task<double> Divide(double a, double b);
    Task<string?> Echo(string? message);

    /// <summary>Throws <see cref="InvalidOperationException"/> with the given message — used to verify
    /// the .NET → TS error propagation surfaces both <c>message</c> and <c>typeName</c>.</summary>
    Task<string> Throw(string message);

    /// <summary>Slow echo — increments an invocation counter, waits, then returns the marker.</summary>
    Task<string> SlowEcho(string marker, int delayMs);
    /// <summary>Current invocation count for SlowEcho — used by the $sys.Reconnect E2E scenario.</summary>
    Task<int> GetSlowEchoInvocationCount();
    /// <summary>Reset the invocation counter. Called at the start of each scenario.</summary>
    Task ResetSlowEchoCounter();

    Task<RpcStream<int>> StreamThenThrow(int count, bool isRealTime);
    Task<RpcStream<int>> StreamPushed(string key);
    Task PushToStream(string key, int[] items, int delayMs);
    Task<bool> IsPushedStreamStopped(string key);
    Task<string> ConsumeStream(RpcStream<int> stream, int delayMs);
}
