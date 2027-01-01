using System.Diagnostics;
using System.Diagnostics.Metrics;
using ActualLab.Interception;
using ActualLab.Interception.Serialization;
using ActualLab.Rpc;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

public class RpcBasicTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var commander = services.AddCommander();
        commander.AddService<TestRpcService>();
        commander.AddService<TestRpcBackend>();

        var rpc = services.AddRpc();
        rpc.AddServerAndClient<ITestRpcService, TestRpcService>();
        rpc.AddServerAndClient<ITestRpcBackend, TestRpcBackend>();
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            UseRandomHandshakeIndex = true,
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcServerPeer(hub, route)
                : new RpcClientPeer(hub, route)
        });
    }

    [Fact]
    public async Task WhenConnectedTest1()
    {
        // arrange
        await using var services = CreateServices();
        // Nothing connects this connection, so its peer is disposed before it ever gets connected
        var peer = services.GetRequiredService<RpcTestClient>().CreateRandomConnection().ClientPeer;

        // act
        var whenConnectedTask = peer.WhenConnected();
        await peer.DisposeAsync();

        // assert
        var whenConnectedResult = await whenConnectedTask.ResultAwait();
        whenConnectedResult.Error.Should().BeOfType<RpcReconnectFailedException>();
    }

    [Fact]
    public async Task WhenConnectedTest2()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var peer = connection.ClientPeer;

        // act + assert: connected
        await peer.WhenConnected();
        peer.WhenConnected().IsCompletedSuccessfully.Should().BeTrue();

        // act + assert: disconnected
        await connection.Disconnect();
        var whenConnectedResult = await peer.WhenConnected(TimeSpan.FromSeconds(1)).ResultAwait();
        whenConnectedResult.Error.Should().BeOfType<RpcTimeoutException>()
            .Which.TimeoutKind.Should().Be(RpcTimeoutKind.Connect);

        // act + assert: disposed
        var whenConnectedTask = peer.WhenConnected(TimeSpan.FromHours(1));
        await peer.DisposeAsync();
        whenConnectedResult = await whenConnectedTask.ResultAwait();
        whenConnectedResult.Error.Should().BeOfType<RpcReconnectFailedException>();
    }

    [Fact]
    public async Task TraceTest()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddSingleton<RpcDiagnosticsOptions>(_ => RpcDiagnosticsOptions.Default with {
                CallTracerFactory = methodDef => new TestRpcCallTracer(methodDef),
            });
        });
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();

        var divMethod = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];
        var divTracer = (TestRpcCallTracer)divMethod.Tracer!;

        // act + assert
        divTracer.EnterCount.Should().Be(0);
        divTracer.ExitCount.Should().Be(0);
        divTracer.ErrorCount.Should().Be(0);
        (await client.Div(6, 2)).Should().Be(3);
        await Assert.ThrowsAsync<DivideByZeroException>(
            () => client.Div(1, 0));
        await AssertNoCalls(clientPeer, Out);

        // assert: tracer counts
        divTracer.EnterCount.Should().Be(2);
        divTracer.ExitCount.Should().Be(2);
        divTracer.ErrorCount.Should().Be(1);
    }

    [Fact]
    public async Task TraceActivityTest()
    {
        // arrange
        await using var services = CreateServices();
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();

        var divMethod = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];
        var divTracer = (RpcDefaultCallTracer)divMethod.Tracer!;
        divTracer.InboundDurationHistogram.Should().NotBeNull();

        // act + assert
        (await client.Div(6, 2)).Should().Be(3);
        await Assert.ThrowsAsync<DivideByZeroException>(
            () => client.Div(1, 0));
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public async Task CallMetricsTest()
    {
        // arrange
        var measurements = new ConcurrentQueue<(
            string Name,
            double Value,
            KeyValuePair<string, object?>[] Tags)>();
        var publishedNames = new ConcurrentQueue<string>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) => {
            if (!ReferenceEquals(instrument.Meter, RpcInstruments.Meter))
                return;

            publishedNames.Enqueue(instrument.Name);
            if (instrument is Histogram<double>)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Enqueue((instrument.Name, value, tags.ToArray())));
        listener.Start();

        await using var services = CreateServices();
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        var method = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];

        // act
        (await client.Div(6, 2)).Should().Be(3);
        await Assert.ThrowsAsync<DivideByZeroException>(() => client.Div(1, 0));
        await AssertNoCalls(clientPeer, Out);

        // assert
        RpcInstruments.InboundDurationHistogram.Name.Should().Be("rpc.server.call.duration");
        RpcInstruments.InboundDurationHistogram.Unit.Should().Be("ms");
        RpcInstruments.OutboundDurationHistogram.Name.Should().Be("rpc.client.call.duration");
        RpcInstruments.OutboundDurationHistogram.Unit.Should().Be("ms");
        measurements.Should().Contain(x =>
            x.Name == RpcInstruments.InboundDurationHistogram.Name
            && HasTag(x.Tags, "rpc.method", method.FullName)
            && HasTag(x.Tags, "rpc.system.name", "actuallab.rpc"));
        measurements.Should().Contain(x =>
            x.Name == RpcInstruments.OutboundDurationHistogram.Name
            && HasTag(x.Tags, "rpc.method", method.FullName)
            && HasTag(x.Tags, "rpc.system.name", "actuallab.rpc"));
        measurements.Should().Contain(x => HasTag(
            x.Tags, "error.type", typeof(DivideByZeroException).FullName!));
        measurements.Should().OnlyContain(x => x.Value >= 0);
        publishedNames.Should().NotContain(x => x.StartsWith("rpc.server.ITestRpcService", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RerouteMetricsTest()
    {
        // arrange
        await using var services = CreateServices();
        var method = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];

        var measurements = new ConcurrentQueue<KeyValuePair<string, object?>[]>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) => {
            if (ReferenceEquals(instrument, RpcInstruments.OutboundRerouteCounter))
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) => {
            // The counter is process-wide, so the tests running in parallel use it too
            if (!HasTag(tags.ToArray(), "rpc.method", method.FullName))
                return;

            value.Should().Be(1);
            measurements.Enqueue(tags.ToArray());
        });
        listener.Start();

        // act
        RpcInstruments.RegisterReroute(method, RpcRoutingMode.Inbound);

        // assert
        RpcInstruments.OutboundRerouteCounter.Name.Should().Be("rpc.client.reroute.count");
        RpcInstruments.OutboundRerouteCounter.Unit.Should().Be("{reroute}");
        measurements.Should().ContainSingle();
        var tags = measurements.Single();
        HasTag(tags, "rpc.method.kind", "query").Should().BeTrue();
        HasTag(tags, "rpc.routing.mode", "inbound").Should().BeTrue();
    }

    [Fact]
    public async Task TraceActivityPropagationWithoutOutboundActivityTest()
    {
        // arrange
        var stoppedActivities = new ConcurrentQueue<Activity>();
        // Read first: listening from inside RpcInstruments' type initializer would see a null ActivitySource
        var activitySourceName = RpcInstruments.ActivitySource.Name;
        using var listener = new ActivityListener {
            ShouldListenTo = source => source.Name == activitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = stoppedActivities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        await using var services = CreateServices(s => {
            s.AddSingleton<RpcDiagnosticsOptions>(_ => RpcDiagnosticsOptions.Default with {
                CallTracerFactory = methodDef => new RpcDefaultCallTracer(
                    methodDef, mustTraceInbound: true, mustTraceOutbound: false),
            });
        });
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        var divMethod = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];
        var divTracer = (RpcDefaultCallTracer)divMethod.Tracer!;
        using var parent = new Activity("parent").SetIdFormat(ActivityIdFormat.W3C).Start();
        var parentContext = parent.Context;

        // act
        (await client.Div(6, 2)).Should().Be(3);
        await AssertNoCalls(clientPeer, Out);

        // assert
        // Activity listeners are process-wide, so the trace id is the only thing separating
        // this test's activities from the ones concurrently running tests produce
        var ownActivities = stoppedActivities.Where(a => a.TraceId == parentContext.TraceId);
        await WaitFor(() => ownActivities.Any(a =>
            a.Kind == ActivityKind.Server && a.DisplayName == divTracer.InboundCallName));

        var serverActivity = ownActivities.Single(a =>
            a.Kind == ActivityKind.Server && a.DisplayName == divTracer.InboundCallName);
        serverActivity.TraceId.Should().Be(parentContext.TraceId);
        serverActivity.ParentSpanId.Should().Be(parentContext.SpanId);
        serverActivity.Links.Should().BeEmpty();
        serverActivity.GetTagItem("rpc.system.name").Should().Be("actuallab.rpc");
        serverActivity.GetTagItem("rpc.method").Should().Be(divMethod.FullName);
    }

    [Fact]
    public void TraceHeaderInjectionTest()
    {
        // arrange
        var activityContext = new ActivityContext(
            ActivityTraceId.CreateRandom(),
            ActivitySpanId.CreateRandom(),
            ActivityTraceFlags.Recorded,
            "new-state");
        var originalHeaders = new[] {
            new RpcHeader(WellKnownRpcHeaders.W3CTraceParent, "old-parent-1"),
            new RpcHeader(WellKnownRpcHeaders.W3CTraceState, "old-state-1"),
            new RpcHeader("custom", "value"),
            new RpcHeader(WellKnownRpcHeaders.W3CTraceParent, "old-parent-2"),
            new RpcHeader(WellKnownRpcHeaders.W3CTraceState, "old-state-2"),
        };

        // act
        var headers = RpcActivityInjector.Inject(originalHeaders, activityContext);

        // assert
        originalHeaders[0].AsText().Should().Be("old-parent-1");
        headers.Count(h => h.Key == WellKnownRpcHeaders.W3CTraceParent).Should().Be(1);
        headers.Count(h => h.Key == WellKnownRpcHeaders.W3CTraceState).Should().Be(1);
        headers.TryGet(new RpcHeaderKey("custom")).Should().Be("value");
        RpcActivityInjector.TryExtract(headers, out var extractedContext).Should().BeTrue();
        extractedContext.TraceId.Should().Be(activityContext.TraceId);
        extractedContext.SpanId.Should().Be(activityContext.SpanId);
        extractedContext.TraceFlags.Should().Be(activityContext.TraceFlags);
        extractedContext.TraceState.Should().Be(activityContext.TraceState);
    }

    [Fact]
    public async Task AmbientActivityContextPropagationCanBeDisabledTest()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddSingleton<RpcDiagnosticsOptions>(_ => RpcDiagnosticsOptions.Default with {
                MustPropagateAmbientActivityContext = false,
                CallTracerFactory = _ => null,
            });
        });
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var method = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];
        using var parent = new Activity("parent").SetIdFormat(ActivityIdFormat.W3C).Start();

        // act
        var context = new RpcOutboundContext(clientPeer);
        var call = context.PrepareCall(method, ArgumentList.New<int?, int>(6, 2))!;
        var message = call.CreateOutboundMessage(call.Id, method.HasPolymorphicArguments, sendHandler: null);
        call.Register();
        call.SetResult(3, context: null);

        // assert
        context.ParentActivityContext.Should().Be(default(ActivityContext));
        RpcActivityInjector.TryExtract(message.Headers, out _).Should().BeFalse();
    }

    [Fact]
    public async Task TraceErrorActivityTest()
    {
        // arrange
        var stoppedActivities = new ConcurrentQueue<Activity>();
        // Read first: listening from inside RpcInstruments' type initializer would see a null ActivitySource
        var activitySourceName = RpcInstruments.ActivitySource.Name;
        using var listener = new ActivityListener {
            ShouldListenTo = source => source.Name == activitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = stoppedActivities.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        await using var services = CreateServices();
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        var method = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["Div:2"];
        var tracer = (RpcDefaultCallTracer)method.Tracer!;
        using var parent = new Activity("parent").SetIdFormat(ActivityIdFormat.W3C).Start();
        var parentContext = parent.Context;

        // act
        await Assert.ThrowsAsync<DivideByZeroException>(() => client.Div(1, 0));
        await AssertNoCalls(clientPeer, Out);

        // assert
        // Activity listeners are process-wide, so the trace id is the only thing separating
        // this test's activities from the ones concurrently running tests produce
        var ownActivities = stoppedActivities.Where(a => a.TraceId == parentContext.TraceId
            && (a.DisplayName == tracer.InboundCallName || a.DisplayName == tracer.OutboundCallName));
        await WaitFor(() => ownActivities.Count() == 2);

        var activities = ownActivities.ToArray();
        activities.Should().HaveCount(2);
        activities.Should().OnlyContain(a => a.Status == ActivityStatusCode.Error);
        activities.Should().OnlyContain(a => Equals(
            a.GetTagItem("error.type"), typeof(DivideByZeroException).FullName));
        activities.Should().OnlyContain(a => a.Events.Single().Name == "exception");
        activities.Should().OnlyContain(a => Equals(
            a.Events.Single().Tags.Single(t => t.Key == "exception.type").Value,
            typeof(DivideByZeroException).FullName));
        activities.Should().OnlyContain(a =>
            !a.Events.Single().Tags.Single(t => t.Key == "exception.message").Value!.ToString()!.IsNullOrEmpty());
        activities.Should().OnlyContain(a =>
            !a.Events.Single().Tags.Single(t => t.Key == "exception.stacktrace").Value!.ToString()!.IsNullOrEmpty());
    }

    [Fact]
    public async Task RpcMethodAttributeTest()
    {
        // arrange
        await using var services = CreateServices();
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // assert: the method def
        var method = services.RpcHub().ServiceRegistry[typeof(ITestRpcService)]["RenamedMethod"];
        method.OutboundCallTimeouts.RunTimeout.Should().Be(TimeSpan.FromSeconds(0.5));
        method.LocalExecutionMode.Should().Be(RpcLocalExecutionMode.Unconstrained);

        // act + assert: the call
        (await client.AddWithAttribute(3, 4)).Should().Be(7);
        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    [Slow]
    public async Task CommandTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var clientPeer = connection.ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();

        // act + assert: calls
        (await client.OnHello(new HelloCommand("X"))).Should().Be("Hello, X!");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => client.OnHello(new HelloCommand("error")));
#if NET6_0_OR_GREATER
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => client.OnHello(null!)); // That's due to RpcCallValidator
#endif

        // act + assert: a connect timeout
        await connection.Disconnect();
        // NOTE: It won't throw under the debugger due to debug mode timeouts
        var connectTimeout = await Assert.ThrowsAsync<RpcTimeoutException>(
            // The default connect timeout is 1.5s
            () => client.OnHello(new HelloCommand("X", TimeSpan.FromSeconds(3))));
        connectTimeout.TimeoutKind.Should().Be(RpcTimeoutKind.Connect);
        await Delay(0.1);
        await AssertNoCalls(clientPeer, Out);

        // act + assert: a run timeout
        await connection.Connect();
        // NOTE: It won't throw under the debugger due to debug mode timeouts
        var runTimeout = await Assert.ThrowsAsync<RpcTimeoutException>(
            // The default run timeout is 10s, but checks are every 10s or so
            () => client.OnHello(new HelloCommand("X", TimeSpan.FromSeconds(30))));
        runTimeout.TimeoutKind.Should().Be(RpcTimeoutKind.Run);

        await AssertNoCalls(clientPeer, Out);
    }

    [Fact]
    public void RpcSerializableAttributeTest()
    {
        // NonPolymorphicBase is abstract, so it would normally be polymorphic.
        // But [RpcSerializable] overrides that.
        ArgumentListSerializer.IsPolymorphic(typeof(NonPolymorphicBase)).Should().BeFalse();
        ArgumentListSerializer.IsPolymorphic(typeof(NonPolymorphicDerived)).Should().BeFalse();

        // Types without [RpcSerializable] still follow the default rules
        ArgumentListSerializer.IsPolymorphic(typeof(ITuple)).Should().BeTrue();
        ArgumentListSerializer.IsPolymorphic(typeof(object)).Should().BeTrue();
        ArgumentListSerializer.IsPolymorphic(typeof(string)).Should().BeFalse();
        ArgumentListSerializer.IsPolymorphic(typeof(int)).Should().BeFalse();
    }

    [FullRunOnlyTheory]
    [InlineData(1000)]
    [InlineData(5000)]
    [InlineData(10_000)]
    [InlineData(50_000)]
    [InlineData(200_000)]
    [InlineData(1000_000)]
    public async Task PerformanceTest(int iterationCount)
    {
        // arrange
        if (TestRunnerInfo.IsBuildAgent())
            iterationCount = 100;

        UseLogging = false;
        await using var services = CreateServices();
        var clientPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestRpcService>();
        await client.Div(1, 1);
        await AssertNoCalls(clientPeer, Out);

        // act + assert
        var startedAt = CpuTimestamp.Now;
        for (var i = iterationCount; i > 0; i--)
            if (i != await client.Add(i, 0).ConfigureAwait(false))
                Assert.Fail("Wrong result.");
        var elapsed = startedAt.Elapsed;
        WriteLine($"{iterationCount}: {iterationCount / elapsed.TotalSeconds:F} ops/s");
        await AssertNoCalls(clientPeer, Out);
    }

    [FullRunOnlyTheory]
    [InlineData(1000)]
    [InlineData(5000)]
    [InlineData(10_000)]
    [InlineData(50_000)]
    [InlineData(200_000)]
    public async Task StreamPerformanceTest(int itemCount)
    {
        // arrange
        if (TestRunnerInfo.IsBuildAgent())
            itemCount = 100;

        UseLogging = false;
        await using var services = CreateServices();
        var client = services.RpcHub().GetClient<ITestRpcService>();
        var stream = await client.StreamInt32(200);
        await stream.CountAsync();

        // act + assert
        stream = await client.StreamInt32(itemCount);
        var startedAt = CpuTimestamp.Now;
        (await stream.CountAsync()).Should().Be(itemCount);
        var elapsed = startedAt.Elapsed;
        WriteLine($"{itemCount}: {itemCount / elapsed.TotalSeconds:F} ops/s");
    }

    // Private methods

    private static bool HasTag(
        IEnumerable<KeyValuePair<string, object?>> tags,
        string name,
        object value)
        => tags.Any(x => x.Key == name && Equals(x.Value, value));

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++) {
            if (condition.Invoke())
                return;

            await Task.Delay(10);
        }
        Assert.Fail("The expected RPC trace wasn't completed.");
    }
}
