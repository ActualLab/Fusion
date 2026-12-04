using ActualLab.Rpc;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Rpc;

// Asserts a wall-clock lag bound, so it runs in the exclusive time-sensitive slice
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RpcWebSocketStreamLagTest : RpcTestBase
{
    public RpcWebSocketStreamLagTest(ITestOutputHelper @out) : base(@out)
        => ExposeBackend = true;

    protected override void ConfigureServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureServices(services, isClient);
        RpcWebSocketTest.AddTestServices(services, isClient);
    }

    [Fact]
    public async Task StreamLagTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var services = ClientServices;
        var peer = services.RpcHub().GetClientPeer(ClientPeerRef);
        var client = services.RpcHub().GetClient<ITestRpcServiceClient>();
        var systemClock = services.Clocks().SystemClock;

        // act + assert
        (await client.Div(6, 2)).Should().Be(3); // To make sure everything is set up
        var tasks = new List<Task>();
        var countRandom = new Random(31);
        for (var iteration = 0; iteration < 200; iteration++) {
            var count = countRandom.Next(30);
            var stream = RpcStream.New(GetStream(iteration, count));
            tasks.Add(client.CheckLag(stream, count));
        }
        await Task.WhenAll(tasks);
        return;

        async IAsyncEnumerable<Moment> GetStream(int iteration, int count)
        {
            var random = new Random(33 + iteration);
            for (var i = 0; i < count; i++) {
                if (random.NextDouble() < 0.2)
                    await Task.Delay(200);
                yield return systemClock.Now;
            }
        }
    }
}

#if NET5_0_OR_GREATER
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RpcHttpStreamLagTest : RpcWebSocketStreamLagTest
{
    public RpcHttpStreamLagTest(ITestOutputHelper @out) : base(@out)
        => UseHttpClient = true;
}
#endif
