using ActualLab.Rpc;
using ActualLab.Tests.Rpc;

namespace ActualLab.Tests.Conformance;

/// <summary>
/// The RPC scenarios every transport must pass, each run over <see cref="RpcTestFormats.Conformance"/>.
/// A derived class picks the transport and excludes a scenario it can't support
/// by overriding it with <c>[Theory(Skip = "reason")]</c>.
/// </summary>
public abstract class RpcConformanceTestBase(RpcTestTransport transport, ITestOutputHelper @out) : TestBase(@out)
{
    protected RpcTestTransport Transport { get; } = transport;
    // Local calls invoke the server instance directly, so nothing is serialized
    protected bool IsSerializing => Transport is not RpcTestTransport.Local;

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    [Smoke]
    public virtual async Task BasicCall(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);

        // act
        var result1 = await client.Div(6, 2);
        var result2 = await client.Div(6, 2);
        var result3 = await client.Div(10, 2);
        var nullResult = await client.Div(null, 2);
        var divByZero = await Capture(() => client.Div(1, 0));

        // assert
        result1.Should().Be(3);
        result2.Should().Be(3);
        result3.Should().Be(5);
        nullResult.Should().BeNull();
        divByZero.Error.Should().BeOfType<DivideByZeroException>();
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task Multicall(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);

        // act
        var tasks = Enumerable.Range(0, 100).Select(i => client.Add(0, i)).ToArray();
        var results = await Task.WhenAll(tasks);

        // assert
        results.Should().Equal(Enumerable.Range(0, 100).Select(i => (int?)i));
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task Command(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var commander = host.ClientServices.Commander();
        var client = GetClient<ITestRpcService>(host);

        // act
        var commanderResult = await commander.Call(new HelloCommand("ok"));
        var clientResult = await client.OnHello(new HelloCommand("X"));
        var error = await Capture(() => commander.Call(new HelloCommand("error")));

        // assert
        commanderResult.Should().Be("Hello, ok!");
        clientResult.Should().Be("Hello, X!");
        error.Error.Should().BeOfType<ArgumentOutOfRangeException>();
        await host.AssertNoCalls();
    }

    // Asserts timing rather than serialization, so it runs on the default format only
    [Fact]
    public virtual async Task NoWait()
    {
        // arrange
        await using var host = await NewHost(RpcTestFormats.Default);
        var client = GetClient<ITestRpcService>(host);
        // A no-wait call is dropped while there's no connection
        await client.Add(1, 1);

        // act
        await client.MaybeSet("a", "b");

        // assert
        await TestExt.When(async () => {
            var result = await client.Get("a");
            result.Should().Be("b");
        }, TimeSpan.FromSeconds(1));

        // act
        await client.MaybeSet("a", "c");

        // assert
        await TestExt.When(async () => {
            var result = await client.Get("a");
            result.Should().Be("c");
        }, TimeSpan.FromSeconds(1));
        await host.AssertNoCalls();
    }

    // Asserts timing rather than serialization, so it runs on the default format only
    [Fact]
    public virtual async Task Delay()
    {
        // arrange
        await using var host = await NewHost(RpcTestFormats.Default);
        var client = GetClient<ITestRpcService>(host);
        await client.Add(1, 1); // Warm-up

        // act
        var startedAt = CpuTimestamp.Now;
        await client.Delay(TimeSpan.FromMilliseconds(200));
        var delayDuration = startedAt.Elapsed;

        using var shortCts = new CancellationTokenSource(1);
        startedAt = CpuTimestamp.Now;
        var shortDelay = await Capture(() => client.Delay(TimeSpan.FromHours(1), shortCts.Token));
        var shortDelayDuration = startedAt.Elapsed;

        using var longCts = new CancellationTokenSource(500);
        startedAt = CpuTimestamp.Now;
        var longDelay = await Capture(() => client.Delay(TimeSpan.FromHours(1), longCts.Token));
        var longDelayDuration = startedAt.Elapsed;

        // assert
        delayDuration.TotalMilliseconds.Should().BeInRange(100, 500);
        shortDelay.Error.Should().BeAssignableTo<OperationCanceledException>();
        shortDelayDuration.TotalMilliseconds.Should().BeInRange(0, 500);
        longDelay.Error.Should().BeAssignableTo<OperationCanceledException>();
        longDelayDuration.TotalMilliseconds.Should().BeInRange(300, 1000);
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task Cancellation(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);

        // act
        var baseCancellationCount = await client.GetCancellationCount();
        using var cts = new CancellationTokenSource(100);
        var result = await Capture(() => client.Delay(TimeSpan.FromSeconds(10), cts.Token));

        // assert
        result.Error.Should().BeAssignableTo<OperationCanceledException>();
        // The server sees the cancellation a bit later than the client
        await TestExt.When(async () => {
            var cancellationCount = await client.GetCancellationCount();
            (cancellationCount - baseCancellationCount).Should().Be(1);
        }, TimeSpan.FromSeconds(5));
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task Polymorph(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);
        var backendClient = GetClient<ITestRpcBackend>(host);
        var tuple = new Tuple<int>(1);

        // act
        var nullResult = await Capture(() => backendClient.Polymorph(null));
        var backendResult = await Capture(() => backendClient.Polymorph(tuple));
        var argResult = await Capture(() => client.PolymorphArg(new Tuple<int>(1)));
        var resultResult = await Capture(() => client.PolymorphResult(2));

        // assert
        if (MustRejectPolymorphicValues(wireFormat)) {
            // The client fails to send a polymorphic argument, and the server fails to send a polymorphic result
            backendResult.Error.Should().BeOfType<SerializationException>();
            argResult.Error.Should().BeOfType<SerializationException>();
            resultResult.HasError.Should().BeTrue();
            return;
        }

        nullResult.Value.Should().BeNull();
        backendResult.Value.Should().Be(tuple);
        if (IsSerializing)
            backendResult.Value.Should().NotBeSameAs(tuple);
        argResult.Value.Should().Be(1);
        resultResult.Value.Should().Be(new Tuple<int>(2));
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task NonPolymorph(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);
        var serviceDef = host.ClientServices.RpcHub().ServiceRegistry[typeof(ITestRpcService)];
        var methodDef = serviceDef["NonPolymorphRoundtrip:2"];
        var item1 = new NonPolymorphicDerived { Value = 42, Tag = "test" };
        var item2 = new NonPolymorphicDerived2 { Value = 7, Score = 3.14 };

        // act
        var result1 = await Capture(() => client.NonPolymorphRoundtrip(item1));
        var result2 = await Capture(() => client.NonPolymorphRoundtrip(item2));
        var itemsResult = await Capture(async () => {
            var stream = await client.StreamNonPolymorph(10);
            return await stream.ToListAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        });

        // assert
        methodDef.HasPolymorphicArguments.Should().BeFalse();
        methodDef.HasPolymorphicResult.Should().BeFalse();
        if (IsSerializing && IsNerdbank(wireFormat)) {
            // NonPolymorphicBase declares its subtypes with MessagePack and MemoryPack union attributes only
            const string nerdbankErrorTypeName = "Nerdbank.MessagePack.MessagePackSerializationException";
            result1.Error!.GetType().FullName.Should().Be(nerdbankErrorTypeName);
            result2.Error!.GetType().FullName.Should().Be(nerdbankErrorTypeName);
            itemsResult.Error.Should().BeOfType<SerializationException>();
            return;
        }

        result1.Value.Should().BeOfType<NonPolymorphicDerived>()
            .Which.Tag.Should().Be("test");
        result1.Value.Value.Should().Be(42);
        result2.Value.Should().BeOfType<NonPolymorphicDerived2>()
            .Which.Score.Should().Be(3.14);
        result2.Value.Value.Should().Be(7);
        var items = itemsResult.Value;
        items.Should().HaveCount(10);
        for (var i = 0; i < items.Count; i++) {
            items[i].Value.Should().Be(i);
            if (i % 2 == 0)
                items[i].Should().BeOfType<NonPolymorphicDerived>()
                    .Which.Tag.Should().Be($"tag-{i}");
            else
                items[i].Should().BeOfType<NonPolymorphicDerived2>()
                    .Which.Score.Should().Be(i * 0.5);
        }
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual Task Stream(string wireFormat)
        => StreamScenario(wireFormat, allowReconnect: true);

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual Task StreamWithoutReconnect(string wireFormat)
        => StreamScenario(wireFormat, allowReconnect: false);

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task StreamInput(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);
        int[] lengths = [0, 1, 2, 10, 99];

        // act
        var counts = new List<int>();
        foreach (var length in lengths) {
            var items = RpcStream.New(Enumerable.Range(0, length));
            counts.Add(await client.Count(items));
        }

        // assert
        counts.Should().Equal(lengths);
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task StreamItemSerializationFailure(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);

        // act
        var tuples = await client.StreamTuples(10);
        var unreadableItems = await client.StreamUnreadable(10);
        var whenTuplesRead = tuples.ToListAsync().AsTask();
        var whenUnreadableItemsRead = unreadableItems.ToListAsync().AsTask();
        await Task.WhenAny(
            Task.WhenAll(whenTuplesRead, whenUnreadableItemsRead),
            Task.Delay(TimeSpan.FromSeconds(10)));

        // assert
        // An item the format can't write or read ends the stream with an error rather than being resent forever
        whenTuplesRead.IsCompleted.Should().BeTrue();
        whenTuplesRead.IsFaulted.Should().Be(MustRejectPolymorphicValues(wireFormat));
        whenUnreadableItemsRead.IsCompleted.Should().BeTrue();
        // UnreadableItem has no MessagePack or MemoryPack attributes, so these formats can't write it,
        // and its System.Text.Json converter can't read it; Newtonsoft.Json and Nerdbank.MessagePack round-trip it
        whenUnreadableItemsRead.IsFaulted.Should().Be(!(IsNewtonsoftJson(wireFormat) || IsNerdbank(wireFormat)));
        await host.AssertNoCalls();
    }

    [Theory, MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public virtual async Task EndpointNotFound(string wireFormat)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcMissingService>(host);

        // act
        var result = await Capture(() => client.NoSuchMethod(1, 2, 3, 4));

        // assert
        var error = result.Error.Should().BeOfType<RpcException>().Subject;
        error.Message.Should().StartWith("Endpoint not found:");
        error.Message.Should().ContainAny("NoSuchMethod", "Service.Method<");
        await host.AssertNoCalls();
    }

    // Protected methods

    protected Task<RpcTestHost> NewHost(string wireFormat)
    {
        var options = new RpcTestHostOptions {
            Transport = Transport,
            WireFormat = wireFormat,
            ExposeBackend = true,
        };
        return NewRpcHost(host => host
            .AddService<ITestRpcService, TestRpcService>()
            .AddService<ITestRpcBackend, TestRpcBackend>()
            .ConfigureServices((services, isClient) => {
                if (isClient || options.IsSingleContainer)
                    services.AddRpc().AddClient<ITestRpcMissingService>();
            }),
            options);
    }

    // The RPC client: in a single container, resolving TService itself may return the server
    protected static TService GetClient<TService>(RpcTestHost host)
        where TService : class
        => host.ClientServices.RpcHub().GetClient<TService>();

    protected bool MustRejectPolymorphicValues(string wireFormat)
        => IsSerializing && wireFormat.EndsWith("np", StringComparison.Ordinal);

    // Private methods

    private async Task StreamScenario(string wireFormat, bool allowReconnect)
    {
        // arrange
        await using var host = await NewHost(wireFormat);
        var client = GetClient<ITestRpcService>(host);
        var expectedInts = Enumerable.Range(0, 500).ToList();
        var expectedTuples = expectedInts
            .Select(x => (x & 2) == 0 ? (ITuple)new Tuple<int>(x) : new Tuple<long>(x))
            .ToList();
        // A format that can't write polymorphic values streams Int32 items only
        var canStreamTuples = !MustRejectPolymorphicValues(wireFormat);

        // act
        var intStream = allowReconnect
            ? await client.StreamInt32(expectedInts.Count)
            : await client.StreamInt32NoReconnect(expectedInts.Count);
        var ints = await intStream.ToListAsync();
        var tuples = (List<ITuple>?)null;
        if (canStreamTuples) {
            var tupleStream = await client.StreamTuples(expectedTuples.Count, allowReconnect: allowReconnect);
            tuples = await tupleStream.ToListAsync();
        }
        // Both streams fail at item #5
        var partialCount = await CountFailingStreamItems(5);
        var failedRead = await Capture(() => CountFailingStreamItems(int.MaxValue));

        // assert
        ints.Should().Equal(expectedInts);
        if (canStreamTuples)
            tuples.Should().Equal(expectedTuples);
        partialCount.Should().Be(5);
        failedRead.Error.Should().BeOfType<InvalidOperationException>();
        await TestHelpers.AssertNoObjects(host.ClientPeer, Out);
        await host.AssertNoCalls();
        return;

        async Task<int> CountFailingStreamItems(int maxCount) {
            if (canStreamTuples) {
                var tupleStream = await client.StreamTuples(10, 5, allowReconnect: allowReconnect);
                return await tupleStream.Take(maxCount).CountAsync();
            }

            var intStream = allowReconnect
                ? await client.StreamInt32(10, 5)
                : await client.StreamInt32NoReconnect(10, 5);
            return await intStream.Take(maxCount).CountAsync();
        }
    }

    // Local calls may throw synchronously, so a call's error is captured from the call itself, not only its task
    private static async Task<Result<T>> Capture<T>(Func<Task<T>> call)
    {
        try {
            return Result.New(await call.Invoke());
        }
        catch (Exception e) {
            return Result.NewError<T>(e);
        }
    }

    private static bool IsNewtonsoftJson(string wireFormat)
        => wireFormat.StartsWith("njson", StringComparison.Ordinal);

    private static bool IsNerdbank(string wireFormat)
        => wireFormat.StartsWith("nmsgpack", StringComparison.Ordinal);
}

public interface ITestRpcMissingService : IRpcService
{
    public Task<int> NoSuchMethod(int i1, int i2, int i3, int i4, CancellationToken cancellationToken = default);
}
