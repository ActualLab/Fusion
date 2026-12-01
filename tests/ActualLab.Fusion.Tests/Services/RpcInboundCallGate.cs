using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Middlewares;

namespace ActualLab.Fusion.Tests.Services;

/// <summary>
/// An <see cref="IRpcMiddleware"/> holding inbound RPC calls to the methods matching its filter while it's closed.
/// </summary>
public sealed record RpcInboundCallGate : IRpcMiddleware
{
    private TaskCompletionSource<Unit>? _whenOpened;

    public double Priority { get; init; } = RpcInboundMiddlewarePriority.Initial;
    public Func<RpcMethodDef, bool> Filter { get; init; } = _ => true;

    public ClosedScope Close()
    {
        Volatile.Write(ref _whenOpened, TaskCompletionSourceExt.New<Unit>());
        return new ClosedScope(this);
    }

    public void Open()
        => Interlocked.Exchange(ref _whenOpened, null)?.TrySetResult(default);

    public Func<RpcInboundCall, Task<T>> Create<T>(
        RpcMiddlewareContext<T> context,
        Func<RpcInboundCall, Task<T>> next)
    {
        if (!Filter.Invoke(context.MethodDef))
            return next;

        return async call => {
            if (Volatile.Read(ref _whenOpened) is { } whenOpened)
                await whenOpened.Task.ConfigureAwait(false);
            return await next.Invoke(call).ConfigureAwait(false);
        };
    }

    // Nested types

    public readonly struct ClosedScope(RpcInboundCallGate gate) : IDisposable
    {
        public void Dispose()
            => gate.Open();
    }
}
