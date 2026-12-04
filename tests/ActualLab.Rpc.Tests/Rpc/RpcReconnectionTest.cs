using ActualLab.OS;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Middlewares;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Rpc;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
[Stress]
public class RpcReconnectionTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var commander = services.AddCommander();
        var rpc = services.AddRpc();

        rpc.AddServerAndClient<ITestRpcService, TestRpcService>();
        commander.AddHandlers<TestRpcService>();
    }

    [Fact]
    public async Task BasicTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await client.Add(1, 1); // Warm-up

        // act
        var delay = TimeSpan.FromMilliseconds(100);
        var task = client.Delay(delay);
        await connection.Disconnect();
        await Delay(0.05);
        await connection.Connect();

        // assert
        (await task).Should().Be(delay);

        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task BasicStreamTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // act + assert
        var stream = await client.StreamInt32(100, -1, new RandomTimeSpan(0.02, 1));
        var countTask = stream.CountAsync();

        var disruptorCts = new CancellationTokenSource();
        var disruptorTask = ConnectionDisruptor("default", connection, disruptorCts.Token);
        try {
            (await countTask).Should().Be(100);
        }
        finally {
            disruptorCts.CancelAndDisposeSilently();
            await disruptorTask;
        }
    }

    [Fact]
    public async Task NoReconnectStreamDisconnectTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // AllowReconnect=false stream should fail immediately on disconnect (no reconnect needed)
        var stream = await client.StreamInt32NoReconnect(100, -1, new RandomTimeSpan(0.05, 1));
        var enumerator = stream.GetAsyncEnumerator();

        // act + assert: read a few items
        // Read a few items to ensure stream is active
        for (var i = 0; i < 5; i++) {
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            enumerator.Current.Should().Be(i);
        }

        // act: disconnect
        // Disconnect only — do NOT reconnect
        await connection.Disconnect();

        // assert
        // The stream should fail immediately without waiting for reconnect
        await Assert.ThrowsAsync<RpcStreamNotFoundException>(async () => {
            while (await enumerator.MoveNextAsync())
                _ = enumerator.Current;
        });

        await enumerator.DisposeAsync();
    }

    [Fact]
    public async Task NoReconnectStreamSourceCancellationTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var serverPeer = connection.ServerPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // Start a tracked stream with AllowReconnect=false
        var stream = await client.StreamInt32Tracked(allowReconnect: false, delay: new RandomTimeSpan(0.02, 1));
        var enumerator = stream.GetAsyncEnumerator();

        // act + assert: read a few items
        // Read a few items to ensure the server-side source enumerator is active
        for (var i = 0; i < 5; i++) {
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            enumerator.Current.Should().Be(i);
        }

        // Server-side source should NOT be finalized yet
        (await client.IsStreamSourceFinalized()).Should().BeFalse();

        // act + assert: disconnect
        // Disconnect — should trigger server-side cancellation and source finalization
        await connection.Disconnect();

        // The client stream should fail immediately (AllowReconnect=false)
        await Assert.ThrowsAsync<RpcStreamNotFoundException>(async () => {
            while (await enumerator.MoveNextAsync())
                _ = enumerator.Current;
        });
        await enumerator.DisposeAsync();

        // act + assert: reconnect and check the server
        // Reconnect so we can query the server
        await connection.Connect();

        // Verify server-side source enumerator was finalized (finally block ran)
        // Poll with retries to allow async cleanup to propagate
        var finalized = false;
        for (var attempt = 0; attempt < 50 && !finalized; attempt++) {
            await Delay(0.1);
            finalized = await client.IsStreamSourceFinalized();
        }
        finalized.Should().BeTrue("server-side source enumerator should have been finalized on disconnect");

        // Verify server-side shared stream is gone
        foreach (var sharedObject in serverPeer.SharedObjects)
            sharedObject.Should().NotBeOfType<RpcSharedStream<int>>(
                "AllowReconnect=false shared stream should have been disposed");
    }

    [Fact]
    public async Task NoReconnectStreamTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // AllowReconnect=false stream should work initially but fail on peer disconnect
        var stream = await client.StreamInt32NoReconnect(100, -1, new RandomTimeSpan(0.05, 1));
        var enumerator = stream.GetAsyncEnumerator();

        // act + assert: read a few items
        // Verify initial connect works - read a few items
        for (var i = 0; i < 5; i++) {
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            enumerator.Current.Should().Be(i);
        }

        // act: disconnect and reconnect
        // Disconnect and reconnect - client stream must throw, not attempt reconnection
        await connection.Disconnect();
        await Delay(0.05);
        await connection.Connect();

        // assert
        // The stream should fail because AllowReconnect = false
        await Assert.ThrowsAsync<RpcStreamNotFoundException>(async () => {
            while (await enumerator.MoveNextAsync())
                _ = enumerator.Current;
        });

        await enumerator.DisposeAsync();

        // Verify server-side shared stream is gone (instantly died on disconnect)
        var serverPeer = connection.ServerPeer;
        foreach (var sharedObject in serverPeer.SharedObjects)
            sharedObject.Should().NotBeOfType<RpcSharedStream<int>>(
                "AllowReconnect=false shared stream should have been disposed");
    }

    [Fact]
    public async Task StreamNotFoundTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // Start a slow stream
        var stream = await client.StreamInt32(100, -1, new RandomTimeSpan(0.05, 1));
        var enumerator = stream.GetAsyncEnumerator();

        // Read a few items to ensure stream is started on server
        for (var i = 0; i < 5; i++)
            (await enumerator.MoveNextAsync()).Should().BeTrue();

        // Unregister the stream from server's SharedObjects to simulate "not found"
        var serverPeer = connection.ServerPeer;
        foreach (var sharedObject in serverPeer.SharedObjects)
            serverPeer.SharedObjects.Unregister(sharedObject);

        // act
        // Force a reconnect so client tries to resume the stream
        await connection.Disconnect();
        await Delay(0.05);
        await connection.Connect();

        // assert
        // The stream should fail because it's not found on the server
        await Assert.ThrowsAsync<RpcStreamNotFoundException>(async () => {
            while (await enumerator.MoveNextAsync())
                _ = enumerator.Current;
        });

        await enumerator.DisposeAsync();
    }

    [Fact(Timeout = 30_000)]
    public async Task ConcurrentTest()
    {
        // arrange
        UseLogging = false;
        var workerCount = HardwareInfo.ProcessorCount / 2;
        var testDuration = TimeSpan.FromSeconds(10);
        if (TestRunnerInfo.IsBuildAgent()) {
            workerCount = 1;
            testDuration = TimeSpan.FromSeconds(1);
        }

        // act
        var endAt = CpuTimestamp.Now + testDuration;
        var tasks = Enumerable.Range(0, workerCount)
            .Select(i => Task.Run(() => Worker(i.ToString(), endAt)))
            .ToArray();
        await Task.Delay(testDuration);
        var callCount = (await WhenAll(tasks, Out)).Sum();

        // assert
        WriteLine($"Call count: {callCount}");
        callCount.Should().BeGreaterThan(0);
    }

    private async Task<long> Worker(string workerId, CpuTimestamp endAt)
    {
        // ReSharper disable once LocalFunctionHidesMethod
        void WriteLine(string message)
            => Out.WriteLine($"Worker #{workerId}: {message}");

        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await client.Add(1, 1); // Warm-up

        var rnd = new Random();
        var callCount = 0L;
        var disruptorCts = new CancellationTokenSource();
        var disruptorTask = ConnectionDisruptor(workerId, connection, disruptorCts.Token);
        try {
            while (CpuTimestamp.Now < endAt) {
                try {
                    var maxWaitTime = TimeSpanExt.Min(endAt - CpuTimestamp.Now, TimeSpan.FromSeconds(5));
                    // Ensure maxWaitTime is positive to avoid ArgumentOutOfRangeException
                    if (maxWaitTime <= TimeSpan.Zero)
                        break;

                    var delay = TimeSpan.FromMilliseconds(rnd.Next(5, 120));
                    var delayTask = client.Delay(delay).WaitAsync(maxWaitTime);
                    (await delayTask).Should().Be(delay);
                }
                catch (Exception e) when (e is OperationCanceledException or TimeoutException) {
                    // Intended
                }
                callCount++;
            }
        }
        finally {
            WriteLine("stopping");
            disruptorCts.CancelAndDisposeSilently();
            await disruptorTask;
        }

        await AssertNoCalls(connection.ClientPeer, Out);
        await AssertNoCalls(connection.ServerPeer, Out);
        return callCount;
    }

    [Fact(Timeout = 40_000)]
    public async Task ConcurrentStreamTest()
    {
        UseLogging = false;

        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<ITestRpcService>();

        var workerCount = 2;
        if (TestRunnerInfo.IsBuildAgent())
            workerCount = 1;

        // act + assert
        var tasks = Enumerable.Range(0, workerCount)
            .Select(async workerId => {
                var totalCount = 300;
                var stream = await client.StreamInt32(totalCount, -1, new RandomTimeSpan(0.02, 1));
                var count = 0;
                await foreach (var item in stream) {
                    count++;
                    if (item % 10 == 0)
                        WriteLine($"{workerId}: {item}");
                }
                count.Should().Be(totalCount);
            })
            .ToArray();

        var disruptorCts = new CancellationTokenSource();
        var disruptorTask = ConnectionDisruptor("default", connection, disruptorCts.Token);
        try {
            await Task.WhenAll(tasks);
        }
        finally {
            disruptorCts.CancelAndDisposeSilently();
            await disruptorTask;
        }
    }

    // Protected methods

    protected override ServiceProvider CreateServices(Action<IServiceCollection>? configureServices = null)
        => base.CreateServices(services => {
            services.AddRpc().AddMiddleware<RpcInboundCallDelayer>();
            configureServices?.Invoke(services);
        });
}
