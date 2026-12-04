namespace ActualLab.Fusion.Tests.Services;

public interface IReconnectMatrixTester : IComputeService
{
    [ComputeMethod]
    public Task<int> Compute(
        int callKey, int delay, int invalidationDelay, CancellationToken cancellationToken = default);
    public Task<int> GetComputeInvocationCount(int callKey, CancellationToken cancellationToken = default);
    public Task<int> GetInvalidationCount(int callKey, CancellationToken cancellationToken = default);
    public Task<bool> Invalidate(int callKey, CancellationToken cancellationToken = default);
}

public class ReconnectMatrixTester : IReconnectMatrixTester
{
    private readonly ConcurrentDictionary<int, int> _computeInvocations = new();
    private readonly ConcurrentDictionary<int, int> _invalidations = new();
    private readonly ConcurrentDictionary<int, Computed> _lastComputeds = new();

    public virtual async Task<int> Compute(
        int callKey, int delay, int invalidationDelay, CancellationToken cancellationToken = default)
    {
        _computeInvocations.AddOrUpdate(callKey, 1, static (_, n) => n + 1);
        var computed = Computed.GetCurrent();
        _lastComputeds[callKey] = computed;
        // A negative invalidationDelay leaves the invalidation to an Invalidate call
        if (invalidationDelay >= 0)
            _ = Task.Run(async () => {
                await Task.Delay(delay + invalidationDelay, CancellationToken.None).ConfigureAwait(false);
                _invalidations.AddOrUpdate(callKey, 1, static (_, n) => n + 1);
                computed.Invalidate();
            }, CancellationToken.None);
        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        return callKey;
    }

    public virtual Task<int> GetComputeInvocationCount(int callKey, CancellationToken cancellationToken = default)
        => Task.FromResult(_computeInvocations.GetValueOrDefault(callKey));

    public virtual Task<int> GetInvalidationCount(int callKey, CancellationToken cancellationToken = default)
        => Task.FromResult(_invalidations.GetValueOrDefault(callKey));

    public virtual Task<bool> Invalidate(int callKey, CancellationToken cancellationToken = default)
    {
        if (!_lastComputeds.TryGetValue(callKey, out var computed))
            return Task.FromResult(false);

        _invalidations.AddOrUpdate(callKey, 1, static (_, n) => n + 1);
        computed.Invalidate();
        return Task.FromResult(true);
    }
}
