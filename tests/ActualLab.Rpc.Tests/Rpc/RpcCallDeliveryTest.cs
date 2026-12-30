using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;
using ActualLab.Rpc.Testing;
using MessagePack;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// Checks what's sent when a call is cancelled early, can't be serialized, or outlives its connection.
/// </summary>
public class RpcCallDeliveryTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddRpc().AddServerAndClient<IDeliveryTestService, DeliveryTestService>();
        services.AddSingleton<DeliveryTestState>();
        services.AddSingleton<MessageTap>();
        services.AddSingleton(c => RpcInboundCallOptions.Default with {
            ContextFactory = c.GetRequiredService<MessageTap>().CreateContext,
        });
    }

    // Cancellation

    [Fact]
    public async Task CancelledTokenShouldPreventTheCall()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, tap) = await GetClient(services);

        // act
        var callTask = client.Run(1, new CancellationToken(canceled: true));

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => callTask.WaitAsync(Timeout));
        await client.Ping("x"); // Whatever was sent before it is processed by now
        tap.Count("Run:2").Should().Be(0);
        tap.Count("Cancel:0").Should().Be(0);
        await AssertNoCalls(connection.ClientPeer, Out);
    }

    [Fact]
    public async Task CallCancelledBeforeConnectShouldSendNothing()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, tap) = await GetClient(services);
        await connection.Disconnect();
        using var cts = new CancellationTokenSource();

        // act
        var callTask = client.Run(1, cts.Token);
        cts.Cancel();
        await connection.Connect();

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => callTask.WaitAsync(Timeout));
        await client.Ping("x");
        tap.Count("Run:2").Should().Be(0);
        tap.Count("Cancel:0").Should().Be(0);
        await AssertNoCalls(connection.ClientPeer, Out);
    }

    [Fact]
    public async Task CancellingSentCallShouldSendCancel()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, tap) = await GetClient(services);
        using var cts = new CancellationTokenSource();
        var callTask = client.Run(1, cts.Token);
        await TestExt.When(() => tap.Count("Run:2").Should().Be(1), Timeout);

        // act
        cts.Cancel();

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => callTask.WaitAsync(Timeout));
        await TestExt.When(() => tap.Count("Cancel:0").Should().Be(1), Timeout);
        await AssertNoCalls(connection.ClientPeer, Out);
    }

    // Serialization failures

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SerializationFailureShouldFailTheCall(bool mustCaptureCacheKey, bool isSentOnConnect)
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, _) = await GetClient(services);
        var clientPeer = connection.ClientPeer;
        var methodDef = services.RpcHub().ServiceRegistry[typeof(IDeliveryTestService)]["Send:2"];
        var context = new RpcOutboundContext(clientPeer) {
            CacheInfoCapture = mustCaptureCacheKey ? new RpcCacheInfoCapture() : null,
        };
        var call = context.PrepareCall(
            methodDef, ArgumentList.New(new UnserializableItem(), CancellationToken.None))!;
        if (isSentOnConnect)
            await connection.Disconnect();

        // act
        var callTask = call.Invoke();
        if (isSentOnConnect)
            await connection.Connect();

        // assert
        var error = await Record.ExceptionAsync(() => callTask.WaitAsync(Timeout));
        error.Should().NotBeNull().And.NotBeOfType<TimeoutException>();
        (await client.Ping("x").WaitAsync(Timeout)).Should().Be("x");
        await AssertNoCalls(clientPeer, Out);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedResultHeaderShouldFailTheCall(bool mustThrow)
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, _) = await GetClient(services);

        // act
        var callTask = client.RunWithOversizedHeader(mustThrow);

        // assert
        var error = await Record.ExceptionAsync(() => callTask.WaitAsync(Timeout));
        error.Should().NotBeNull().And.NotBeOfType<TimeoutException>();
        (await client.Ping("x").WaitAsync(Timeout)).Should().Be("x");
        await AssertNoCalls(connection.ClientPeer, Out);
        await AssertNoCalls(connection.ServerPeer, Out);
    }

    // Reconnect

    [Theory]
    [InlineData(ReconnectReply.Error, false)]
    [InlineData(ReconnectReply.Malformed, false)]
    [InlineData(ReconnectReply.None, false)]
    [InlineData(ReconnectReply.None, true)]
    public async Task FailedReconciliationShouldResendOrFailCalls(ReconnectReply reply, bool isLost)
    {
        // arrange
        await using var services = CreateServices(s => s.AddSingleton(_ => new RpcLimits(false) {
            ReconnectCallTimeout = TimeSpan.FromSeconds(0.3),
        }));
        var (connection, client, tap) = await GetClient(services);
        var state = services.GetRequiredService<DeliveryTestState>();
        var callTask = client.Run(1);
        var noResendCallTask = client.RunNoResend(2);
        await TestExt.When(() => state.StartCount.Should().Be(2), Timeout);
        var callId = connection.ClientPeer.OutboundCalls.Single(x => x.MethodDef.Name == "Run:2").Id;
        tap.ReconnectReply = reply;
        if (isLost) // The server doesn't know the calls any more, so it never sends their results
            foreach (var inboundCall in connection.ServerPeer.InboundCalls)
                connection.ServerPeer.InboundCalls.Unregister(inboundCall);

        // act
        await connection.Reconnect();

        // assert
        var error = await Assert.ThrowsAsync<RpcException>(() => noResendCallTask.WaitAsync(Timeout));
        error.Message.Should().Contain("AllowResend");
        await TestExt.When(() => tap.Count("Run:2").Should().Be(2, "the call must be resent"), Timeout);
        state.WhenReleasedSource.TrySetResult(default);
        (await callTask.WaitAsync(Timeout)).Should().Be(1);
        await client.Ping("x");
        state.StartCount.Should().Be(isLost ? 3 : 2, "the server must recognize the resent call it knows");
        tap.Count("Ok:1", callId).Should().Be(1);
        await AssertNoCalls(connection.ClientPeer, Out);
    }

    [Fact]
    public async Task DisconnectDuringReconciliationShouldKeepCalls()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, tap) = await GetClient(services);
        var state = services.GetRequiredService<DeliveryTestState>();
        var callTask = client.Run(1);
        var noResendCallTask = client.RunNoResend(2);
        await TestExt.When(() => state.StartCount.Should().Be(2), Timeout);
        tap.ReconnectReply = ReconnectReply.None;
        await connection.Reconnect();
        await TestExt.When(() => tap.Count("Reconnect:3").Should().Be(1), Timeout);

        // act
        tap.ReconnectReply = ReconnectReply.Regular;
        await connection.Reconnect();
        await TestExt.When(() => tap.Count("Reconnect:3").Should().Be(2), Timeout);
        state.WhenReleasedSource.TrySetResult(default);

        // assert
        (await callTask.WaitAsync(Timeout)).Should().Be(1);
        (await noResendCallTask.WaitAsync(Timeout)).Should().Be(2);
        state.StartCount.Should().Be(2);
        await AssertNoCalls(connection.ClientPeer, Out);
    }

    [Fact]
    public async Task RepeatedReprocessShouldSendResultOnce()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, tap) = await GetClient(services);
        var state = services.GetRequiredService<DeliveryTestState>();
        var callTask = client.Run(1);
        await TestExt.When(() => state.StartCount.Should().Be(1), Timeout);
        var call = connection.ServerPeer.InboundCalls.Single();

        // act
        var reprocessTask1 = call.TryReprocess(0, CancellationToken.None)!;
        var reprocessTask2 = call.TryReprocess(0, CancellationToken.None)!;
        state.WhenReleasedSource.TrySetResult(default);
        await Task.WhenAll(reprocessTask1, reprocessTask2).WaitAsync(Timeout);

        // assert
        (await callTask.WaitAsync(Timeout)).Should().Be(1);
        await client.Ping("x");
        tap.Count("Ok:1", call.Id).Should().Be(1);
        call.TryReprocess(0, CancellationToken.None).Should().BeNull("the call is completed");
    }

    [Fact]
    public async Task CallAbortedBeforeItsCompletionShouldSendNothing()
    {
        // arrange
        await using var services = CreateServices();
        var (connection, client, tap) = await GetClient(services);
        var state = services.GetRequiredService<DeliveryTestState>();
        var callTask = client.Run(1);
        await TestExt.When(() => state.StartCount.Should().Be(1), Timeout);
        var call = connection.ServerPeer.InboundCalls.Single();

        // act
        connection.ServerPeer.InboundCalls.Unregister(call);
        state.WhenReleasedSource.TrySetResult(default);
        await call.WhenProcessed!.WaitAsync(Timeout);

        // assert
        await client.Ping("x");
        tap.Count("Ok:1", call.Id).Should().Be(0);
        callTask.IsCompleted.Should().BeFalse();
    }

    // Private methods

    private static async Task<(RpcTestConnection, IDeliveryTestService, MessageTap)> GetClient(
        IServiceProvider services)
    {
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        var client = services.RpcHub().GetClient<IDeliveryTestService>();
        await client.Ping("warmup");
        return (connection, client, services.GetRequiredService<MessageTap>());
    }

    // Nested types

    public enum ReconnectReply { Regular = 0, Error, Malformed, None }

    // Sees every inbound message, and replaces the replies to $sys.Reconnect
    private sealed class MessageTap
    {
        private readonly ConcurrentQueue<(string MethodName, long RelatedId)> _messages = new();
        private int _reconnectReply;

        public ReconnectReply ReconnectReply {
            get => (ReconnectReply)Volatile.Read(ref _reconnectReply);
            set => Volatile.Write(ref _reconnectReply, (int)value);
        }

        public int Count(string methodName, long? relatedId = null)
            => _messages.Count(x => x.MethodName == methodName && (relatedId is null || x.RelatedId == relatedId));

        public RpcInboundContext CreateContext(
            RpcPeer peer, RpcInboundMessage message, CancellationToken peerChangedToken)
        {
            var context = new RpcInboundContext(peer, message, peerChangedToken);
            var methodDef = context.MethodDef!;
            _messages.Enqueue((methodDef.Name, message.RelatedId));
            var reply = ReconnectReply;
            if (reply == ReconnectReply.Regular || !methodDef.IsSystem || methodDef.Name != "Reconnect:3")
                return context;

            var sender = peer.Hub.Services.GetRequiredService<RpcSystemCallSender>();
            if (reply == ReconnectReply.Error)
                sender.Error(peer, message.RelatedId, new RpcException("Too late to reconnect."));
            else if (reply == ReconnectReply.Malformed) {
                var malformedResult = new byte[] { 0x80 }; // An incomplete varint
                new RpcOutboundContext(peer, message.RelatedId)
                    .PrepareCallForSendNoWait(sender.OkMethodDef, ArgumentList.New(malformedResult))!
                    .SendNoWait(needsPolymorphism: false);
            }
            var noOpMethodDef = methodDef.Service["KeepAlive:1"];
            var noOpMessage = new RpcInboundMessage(noOpMethodDef.CallType.Id, 0, noOpMethodDef.Ref, default, null) {
                Arguments = ArgumentList.New(Array.Empty<long>()),
            };
            return new RpcInboundContext(peer, noOpMessage, peerChangedToken);
        }
    }
}

public interface IDeliveryTestService : IRpcService
{
    public Task<string> Ping(string value);
    [RpcMethod(RemoteExecutionMode = RpcRemoteExecutionMode.AwaitForConnection | RpcRemoteExecutionMode.AllowReconnect)]
    public Task<int> RunNoResend(int value, CancellationToken cancellationToken = default);
    public Task<int> Run(int value, CancellationToken cancellationToken = default);
    public Task<int> RunWithOversizedHeader(bool mustThrow);
    public Task<int> Send(UnserializableItem item, CancellationToken cancellationToken = default);
}

public sealed class DeliveryTestState
{
    private int _startCount;

    public readonly TaskCompletionSource<Unit> WhenReleasedSource = TaskCompletionSourceExt.New<Unit>();
    public int StartCount => Volatile.Read(ref _startCount);

    public void RegisterStart()
        => Interlocked.Increment(ref _startCount);
}

public class DeliveryTestService(DeliveryTestState state) : IDeliveryTestService
{
    public Task<string> Ping(string value)
        => Task.FromResult(value);

    public Task<int> RunNoResend(int value, CancellationToken cancellationToken = default)
        => Run(value, cancellationToken);

    public async Task<int> Run(int value, CancellationToken cancellationToken = default)
    {
        state.RegisterStart();
        await state.WhenReleasedSource.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return value;
    }

    public Task<int> RunWithOversizedHeader(bool mustThrow)
    {
        var headerValue = new string('v', RpcByteMessageSerializer.MaxHeaderSize + 1);
        RpcInboundContext.GetCurrent().Call.ResultHeaders = [new RpcHeader("h", headerValue)];
        return mustThrow
            ? throw new InvalidOperationException("Failed.")
            : Task.FromResult(1);
    }

    public Task<int> Send(UnserializableItem item, CancellationToken cancellationToken = default)
        => Task.FromResult(1);
}

[DataContract, MessagePackObject]
public sealed class UnserializableItem
{
    [DataMember(Order = 0), Key(0)]
    public int Value {
        get => throw new InvalidOperationException("Can't be serialized.");
        set { }
    }
}
