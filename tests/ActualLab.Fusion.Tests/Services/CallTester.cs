namespace ActualLab.Fusion.Tests.Services;

public interface ICallTester : IComputeService
{
    [ComputeMethod]
    public Task<int> Get(int key, CancellationToken cancellationToken = default);
    public ValueTask<int> Fail(CancellationToken cancellationToken = default);
}

public interface IDerivedCallTester : ICallTester;

public class CallTester : ICallTester
{
    public int FailCount { get; private set; }

    public virtual Task<int> Get(int key, CancellationToken cancellationToken = default)
        => Task.FromResult(Get(key.ToString(), cancellationToken).Length);

    public async ValueTask<int> Fail(CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        FailCount++;
        throw new ArgumentOutOfRangeException(nameof(cancellationToken));
    }

    // Private methods

    private string Get(string key, CancellationToken cancellationToken)
        => key;
}

public class DerivedCallTester : CallTester, IDerivedCallTester;
