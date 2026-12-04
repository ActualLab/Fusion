using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

// Calls are rerouted, streams aren't: a stream is pinned to the peer it came from,
// so once that peer's route changes, its enumeration must fail with RpcRerouteException.
public class RpcStreamRerouteTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private readonly TestStreamRerouteRef _clientRef = new();
    private readonly RpcRef _serverRef = RpcRef.NewServer("test-stream-reroute", RpcTestBase.DefaultWireFormat);

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var rpc = services.AddRpc();
        rpc.AddServerAndClient<ITestStreamRerouteService, TestStreamRerouteService>();
        services.AddSingleton<RpcOutboundCallOptions>(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = _ => _ => _clientRef,
        });
    }

    protected override void StartServices(IServiceProvider services)
    {
        var testClient = services.GetRequiredService<RpcTestClient>();
        _ = testClient.CreateConnection(_clientRef, _serverRef).Connect();
    }

    [Fact]
    public async Task StreamShouldCompleteWhenRouteIsIntact()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestStreamRerouteService>();

        // act
        var stream = await client.Stream(200, 0);
        var items = await stream.ToListAsync();

        // assert
        items.Should().Equal(Enumerable.Range(0, 200));
    }

    [Fact]
    public async Task WaitingReaderShouldFailWithRerouteOnRouteChange()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestStreamRerouteService>();
        var stream = await client.Stream(10, 30);
        await using var enumerator = stream.GetAsyncEnumerator();
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        enumerator.Current.Should().Be(0);
        var moveNextTask = enumerator.MoveNextAsync().AsTask();
        await Delay(0.2);
        moveNextTask.IsCompleted.Should().BeFalse("the server sends the next item in 30 seconds");

        // act
        _clientRef.Reset();

        // assert
        await Assert.ThrowsAsync<RpcRerouteException>(() => moveNextTask.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAsync<RpcRerouteException>(() => enumerator.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task BufferedItemsShouldNotBeReadAfterRouteChange()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestStreamRerouteService>();
        var stream = await client.Stream(20, 0);
        await using var enumerator = stream.GetAsyncEnumerator();
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        await Delay(0.2); // Lets the remaining items arrive

        // act
        _clientRef.Reset();

        // assert
        await Assert.ThrowsAsync<RpcRerouteException>(() => enumerator.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task CallerCancellationShouldWinOverRouteChange()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestStreamRerouteService>();
        var stream = await client.Stream(10, 30);
        using var cts = new CancellationTokenSource();
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();

        // act
        cts.Cancel();
        _clientRef.Reset();
        var error = await Record.ExceptionAsync(() => enumerator.MoveNextAsync().AsTask());

        // assert
        error.Should().BeAssignableTo<OperationCanceledException>()
            .And.NotBeOfType<RpcRerouteException>();
    }

    [Fact]
    public async Task CompletedStreamShouldEndNormallyAfterRouteChange()
    {
        // arrange
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestStreamRerouteService>();
        var stream = await client.Stream(3, 0);
        await using var enumerator = stream.GetAsyncEnumerator();
        for (var i = 0; i < 3; i++)
            (await enumerator.MoveNextAsync()).Should().BeTrue();
        await Delay(1); // Lets the end of the stream arrive

        // act
        _clientRef.Reset();
        var hasMore = await enumerator.MoveNextAsync();

        // assert
        hasMore.Should().BeFalse("every item was received before the route changed");
    }

    // Nested types

    private sealed class TestStreamRerouteRef : RpcRef
    {
        public TestStreamRerouteRef()
        {
            HostInfo = "test-stream-reroute";
            UseReferentialEquality = true;
            Initialize();
        }

        protected override RpcRoute CreateRoute()
            => new(this);
    }
}

public interface ITestStreamRerouteService : IRpcService
{
    public Task<RpcStream<int>> Stream(int count, double itemDelay);
}

public class TestStreamRerouteService : ITestStreamRerouteService
{
    public virtual Task<RpcStream<int>> Stream(int count, double itemDelay)
        => Task.FromResult(RpcStream.New(Enumerate(count, itemDelay)));

    // Private methods

    private static async IAsyncEnumerable<int> Enumerate(
        int count, double itemDelay,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < count; i++) {
            if (i != 0 && itemDelay > 0)
                await Task.Delay(TimeSpan.FromSeconds(itemDelay), cancellationToken).ConfigureAwait(false);
            yield return i;
        }
    }
}
