using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;

namespace ActualLab.Fusion.Tests.Rpc;

public class FusionRpcReprocessTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly ConcurrentQueue<(string MethodName, long RelatedId)> _messages = new();

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddFusion().AddServerAndClient<IReprocessTestService, ReprocessTestService>();
        services.AddSingleton<ReprocessTestState>();
        services.AddSingleton(_ => RpcInboundCallOptions.Default with {
            ContextFactory = (peer, message, peerChangedToken) => {
                var context = new RpcInboundContext(peer, message, peerChangedToken);
                _messages.Enqueue((context.MethodDef!.Name, message.RelatedId));
                return context;
            },
        });
    }

    [Fact]
    public async Task RepeatedReprocessShouldSendResultAndInvalidationOnce()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, state) = await GetClient(services);
        var computedTask = Computed.Capture(() => client.Get(1)).AsTask();
        await TestExt.When(() => state.StartCount.Should().Be(1), Timeout);
        var call = connection.ServerPeer.InboundCalls.Single();

        // act
        var reprocessTask1 = call.TryReprocess(0, CancellationToken.None)!;
        var reprocessTask2 = call.TryReprocess(0, CancellationToken.None)!;
        state.WhenReleasedSource.TrySetResult(default);

        // assert
        var computed = await computedTask.WaitAsync(Timeout);
        computed.Value.Should().Be(1);
        state.InvalidateGet(services, 1);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        await Task.WhenAll(reprocessTask1, reprocessTask2).WaitAsync(Timeout);
        await client.Ping();
        CountMessages("Ok:1", call.Id).Should().Be(1);
        CountMessages("Invalidate:0", call.Id).Should().Be(1);
        connection.ServerPeer.InboundCalls.Get(call.Id).Should().BeNull();
    }

    [Fact]
    public async Task ResultProducedWhileDisconnectedShouldBeSentOnceOnReconnect()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, state) = await GetClient(services);
        var computedTask = Computed.Capture(() => client.Get(1)).AsTask();
        await TestExt.When(() => state.StartCount.Should().Be(1), Timeout);
        var call = connection.ServerPeer.InboundCalls.Single();

        // act
        await connection.Disconnect();
        state.WhenReleasedSource.TrySetResult(default);
        await call.WhenProcessed!.WaitAsync(Timeout);
        await connection.Connect();

        // assert
        var computed = await computedTask.WaitAsync(Timeout);
        computed.Value.Should().Be(1);
        computed.IsConsistent().Should().BeTrue();
        state.InvalidateGet(services, 1);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        await client.Ping();
        state.StartCount.Should().Be(1);
        CountMessages("Ok:1", call.Id).Should().Be(1);
        CountMessages("Invalidate:0", call.Id).Should().Be(1);
    }

    [Fact]
    public async Task RegularCallToComputeMethodShouldSendResultOnce()
    {
        // arrange
        const long callId = 1_000_000;
        await using var services = CreateServices();
        var (connection, client, state) = await GetClient(services);
        var methodDef = services.RpcHub().ServiceRegistry[typeof(IReprocessTestService)]["Get:2"];
        var message = new RpcInboundMessage(RpcCallTypeIds.Regular, callId, methodDef.Ref, default, null) {
            Arguments = ArgumentList.New(1, CancellationToken.None),
        };
        var call = new RpcInboundContext(connection.ServerPeer, message, CancellationToken.None).Call;
        var processTask = call.Process(CancellationToken.None);
        await TestExt.When(() => state.StartCount.Should().Be(1), Timeout);

        // act
        var reprocessTask1 = call.TryReprocess(0, CancellationToken.None)!;
        var reprocessTask2 = call.TryReprocess(0, CancellationToken.None)!;
        state.WhenReleasedSource.TrySetResult(default);
        await Task.WhenAll(processTask, reprocessTask1, reprocessTask2).WaitAsync(Timeout);

        // assert
        await client.Ping();
        CountMessages("Ok:1", callId).Should().Be(1);
        CountMessages("Invalidate:0", callId).Should().Be(0);
        connection.ServerPeer.InboundCalls.Get(callId).Should().BeNull();
    }

    [Fact]
    public async Task CancelledTokenShouldPreventTheCall()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, state) = await GetClient(services);

        // act
        var callTask = client.Get(1, new CancellationToken(canceled: true));

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => callTask.WaitAsync(Timeout));
        await client.Ping();
        state.StartCount.Should().Be(0);
        _messages.Count(x => x.MethodName is "Get:2" or "Cancel:0").Should().Be(0);
        await AssertNoCalls(connection.ClientPeer, Out);
    }

    // Private methods

    private static async Task<(RpcTestConnection, IReprocessTestService, ReprocessTestState)> GetClient(
        IServiceProvider services)
    {
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<IReprocessTestService>();
        await client.Ping();
        return (connection, client, services.GetRequiredService<ReprocessTestState>());
    }

    private int CountMessages(string methodName, long relatedId)
        => _messages.Count(x => x.MethodName == methodName && x.RelatedId == relatedId);
}

public interface IReprocessTestService : IComputeService
{
    [ComputeMethod]
    public Task<int> Get(int value, CancellationToken cancellationToken = default);
    public Task Ping(CancellationToken cancellationToken = default);
}

public sealed class ReprocessTestState
{
    private int _startCount;

    public readonly TaskCompletionSource<Unit> WhenReleasedSource = TaskCompletionSourceExt.New<Unit>();
    public int StartCount => Volatile.Read(ref _startCount);

    public void RegisterStart()
        => Interlocked.Increment(ref _startCount);

    public void InvalidateGet(IServiceProvider services, int value)
    {
        using var _1 = Invalidation.Begin();
        _ = services.RpcHub().GetServer<IReprocessTestService>().Get(value);
    }
}

public class ReprocessTestService(ReprocessTestState state) : IReprocessTestService
{
    public virtual async Task<int> Get(int value, CancellationToken cancellationToken = default)
    {
        state.RegisterStart();
        await state.WhenReleasedSource.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return value;
    }

    public Task Ping(CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
