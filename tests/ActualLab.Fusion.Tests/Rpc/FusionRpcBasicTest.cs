using System.Diagnostics.Metrics;
using ActualLab.Fusion.Client.Internal;
using ActualLab.Fusion.Extensions;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;
using ActualLab.Testing.Logging;

namespace ActualLab.Fusion.Tests.Rpc;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class FusionRpcBasicTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        var fusion = services.AddFusion();
        fusion.AddService<ICounterService, CounterService>(RpcServiceMode.Distributed);
    }

    [Fact]
    public async Task DistributedTest()
    {
        // arrange
        var services = CreateServices();
        var testClient = services.GetRequiredService<RpcTestClient>();
        var clientPeer = testClient.GetConnection(x => !x.IsBackend).ClientPeer;
        await clientPeer.WhenConnected();

        var counters = services.GetRequiredService<ICounterService>();

        // act + assert
        var c = Computed.GetExisting(() => counters.Get("a"));
        c.Should().BeNull();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(async () => {
            await counters.Get("a");
        });

        await Assert.ThrowsAnyAsync<InvalidOperationException>(async () => {
            await Computed.Capture(() => counters.Get("a"));
        });
    }

    [Fact]
    public async Task ReportsResultReadyOpenCalls()
    {
        // arrange
        var measurements = new ConcurrentQueue<Measurement>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) => {
            if (ReferenceEquals(instrument, RpcInstruments.OpenInboundCallGauge)
                || ReferenceEquals(instrument, RpcInstruments.OpenOutboundCallGauge))
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Enqueue(new Measurement(instrument.Name, value, tags.ToArray())));
        listener.Start();

        await using var services = CreateServices(s => {
            s.AddFusion().AddServerAndClient<IReconnectTester, ReconnectTester>();
            s.AddSingleton(_ => RpcDiagnosticsOptions.Default with {
                OpenCallMetricsPeriodProvider = _ => TimeSpan.FromMilliseconds(20),
            });
            s.AddSingleton(_ => new RpcLimits(useDebugDefaults: false) {
                CallTimeoutCheckPeriod = TimeSpan.FromMilliseconds(20),
            });
        });

        // act
        var client = services.RpcHub().GetClient<IReconnectTester>();
        var computed = await Computed.Capture(() => client.Delay(20, 500)).AsTask();

        // assert
        await WaitFor(() => {
            listener.RecordObservableInstruments();
            return GetStageValue(measurements, RpcInstruments.OpenOutboundCallGauge.Name, "result_ready") > 0
                && GetStageValue(measurements, RpcInstruments.OpenInboundCallGauge.Name, "result_ready") > 0;
        });

        await computed.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task InboundComputeTraceIncludesResponseSerializationTest()
    {
        // arrange
        await using var services = CreateServices();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var peer = connection.ServerPeer;
        await peer.WhenConnected();

        var method = services.RpcHub().ServiceRegistry[typeof(ICounterService)]["Get:2"];
        var message = new RpcInboundMessage(RpcCallTypeIds.Regular, 1, method.Ref, default, null);
        var context = new RpcInboundContext(peer, message, default);
        var call = new TestInboundComputeCall(context) {
            ResultTask = Task.FromResult(1),
        };
        var trace = new TestInboundCallTrace();
        call.Trace = trace;
        peer.InboundCalls.GetOrRegister(call).Should().BeSameAs(call);

        // act
        await call.TryReprocess(0, default)!;

        // assert
        trace.Error.Should().BeSameAs(call.SerializationError);
    }

    [Fact]
    public async Task PeerMonitorTest()
    {
        // arrange
        var services = CreateServices();
        var testClient = services.GetRequiredService<RpcTestClient>();
        var clientPeer = testClient.GetConnection(x => !x.IsBackend).ClientPeer;
        var monitor = new RpcPeerStateMonitor(services.RpcHub(), clientPeer.Ref);
        var state = monitor.State;

        // act + assert: connect
        await state.Computed.When(x => x.Kind == RpcPeerStateKind.JustConnected).WaitAsync(TimeSpan.FromSeconds(1));
        await state.Computed.When(x => x.Kind == RpcPeerStateKind.Connected).WaitAsync(TimeSpan.FromSeconds(2));

        // act + assert: disconnect
        _ = clientPeer.Disconnect(new InvalidOperationException("Disconnected!"));
        await state.Computed.When(x => x.Kind == RpcPeerStateKind.JustDisconnected).WaitAsync(TimeSpan.FromSeconds(1));
        await state.Computed.When(x => x.Kind == RpcPeerStateKind.Disconnected).WaitAsync(TimeSpan.FromSeconds(5));

        // act + assert: reconnect
        await testClient[clientPeer.Ref].Connect();
        await state.Computed.When(x => x.Kind == RpcPeerStateKind.JustConnected).WaitAsync(TimeSpan.FromSeconds(1));
        await state.Computed.When(x => x.Kind == RpcPeerStateKind.Connected).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task PeerMonitorShouldNotSpinOnStoppedPeer()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var services = CreateServices(services => services.AddLogging(x => x.AddProvider(logs)));
        var testClient = services.GetRequiredService<RpcTestClient>();
        var clientPeer = testClient.GetConnection(x => !x.IsBackend).ClientPeer;
        await clientPeer.WhenConnected();
        var monitor = new RpcPeerStateMonitor(services.RpcHub(), clientPeer.Ref);
        await monitor.RawState.Computed.When(x => x.IsConnected).WaitAsync(TimeSpan.FromSeconds(1));

        // act
        await clientPeer.DisposeAsync();
        await Delay(2.5);
        services.RpcHub().GetClientPeer(clientPeer.Ref).Should().BeSameAs(clientPeer);
        await monitor.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(0.5)); // Must interrupt the delay

        // assert
        var restartCount = logs.Content.Split("is terminated, will restart").Length - 1;
        restartCount.Should().BeInRange(2, 3);
        logs.Content.Should().Contain("monitor stopped");
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++) {
            if (condition.Invoke())
                return;

            await Task.Delay(10);
        }
        Assert.Fail("The expected RPC call metrics weren't reported.");
    }

    private static long GetStageValue(
        IEnumerable<Measurement> measurements,
        string instrumentName,
        string stage)
        => measurements.Last(x =>
            x.Name == instrumentName
            && x.Tags.Any(t => t.Key == "rpc.call.stage" && Equals(t.Value, stage))).Value;

    private sealed record Measurement(
        string Name,
        long Value,
        KeyValuePair<string, object?>[] Tags);

    private sealed class TestInboundComputeCall(RpcInboundContext context) : RpcInboundComputeCall(context)
    {
        public readonly Exception SerializationError = new InvalidDataException("Response serialization failed.");

        public override Computed? UntypedComputed => null;

        protected override void SendResult()
        {
            Trace.Should().NotBeNull();
            CompleteTrace(SerializationError);
        }
    }

    private sealed class TestInboundCallTrace() : RpcInboundCallTrace(null)
    {
        public Exception? Error;

        public override void Complete(RpcInboundCall call, Exception? error)
            => Error = error;
    }
}
