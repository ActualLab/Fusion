using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Middlewares;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests.Rpc;

// A routed invalidation is an Invalidate-call-type RPC call (RpcCallTypeIds.Invalidate):
// the receiving host invalidates its own computed instead of computing it.
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RoutedInvalidationTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task BackendPeer_InvalidatesTheComputed()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<ICounterService, CounterService>());
        var (client, computed) = await Setup(services);
        var peer = await GetPeer(services, isBackend: true);

        // act
        await RouteInvalidation(peer, client);

        // assert
        computed.IsConsistent().Should().BeFalse();
    }

    [Fact]
    public async Task NonBackendPeer_IsRejected()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<ICounterService, CounterService>());
        var (client, computed) = await Setup(services);
        var peer = await GetPeer(services, isBackend: false);

        // act + assert
        // The specific error matters: anything that merely fails the call would hide the guard
        // being gone - and the call would otherwise succeed, since Get("a") is local to this host
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => RouteInvalidation(peer, client));
        error.Message.Should().Contain("Backend");

        // Cache-busting an arbitrary key is a capability the mesh has and a client doesn't
        computed.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task NonBackendPeer_CanStillCallTheMethod()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<ICounterService, CounterService>());
        var (client, computed) = await Setup(services);
        var peer = await GetPeer(services, isBackend: false);

        // act + assert
        // What the guard must not do: reject the ordinary calls that are a client's whole purpose
        using (new RpcOutboundCallSetup(peer).Activate())
            (await client.Get("a")).Should().Be(1);

        computed.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task WithoutTheHeader_TheCallIsAnOrdinaryOne()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<ICounterService, CounterService>());
        var (client, computed) = await Setup(services);
        var peer = await GetPeer(services, isBackend: true);

        // act + assert
        using (new RpcOutboundCallSetup(peer).Activate())
            (await client.Get("a")).Should().Be(1);

        computed.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task AsynchronousFailureShouldReachTheCaller()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddFusion().AddServerAndClient<ICounterService, CounterService>();
            s.AddRpc().AddMiddleware(_ => new FailingMiddleware());
        });
        var client = services.RpcHub().GetClient<ICounterService>();
        var peer = await GetPeer(services, isBackend: true);

        // act + assert
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RouteInvalidation(peer, client));
        error.Message.Should().Contain(nameof(FailingMiddleware));
    }

    // Private methods

    // What OperationCompletionHandler.ApplyRouted does, pinned to one peer
    private static async Task RouteInvalidation(RpcPeer peer, ICounterService client)
    {
        using var _1 = new ComputeContext(CallOptions.RouteInvalidation, new InvalidationSource("test")).Activate();
        using var _2 = new RpcOutboundCallSetup(peer).Activate();
        await client.Get("a");
    }

    private static async Task<RpcPeer> GetPeer(IServiceProvider services, bool isBackend)
    {
        var testClient = services.GetRequiredService<RpcTestClient>();
        var peer = testClient.GetConnection(x => x.IsBackend == isBackend).ClientPeer;
        await peer.WhenConnected();
        return peer;
    }

    // The server-side computed is what a routed invalidation has to reach
    private static async Task<(ICounterService Client, Computed<int> Computed)> Setup(IServiceProvider services)
    {
        var server = (CounterService)services.GetRequiredService<ICounterService>();
        await server.Set("a", 1);
        var computed = await Computed.Capture(() => server.Get("a"));
        computed.Value.Should().Be(1);
        computed.IsConsistent().Should().BeTrue();
        return (services.RpcHub().GetClient<ICounterService>(), computed);
    }

    // Nested types

    private sealed record FailingMiddleware : IRpcMiddleware
    {
        // It must be called by the invalidation handler
        public double Priority => RpcInboundMiddlewarePriority.Final - 1;

        public Func<RpcInboundCall, Task<T>> Create<T>(
            RpcMiddlewareContext<T> context, Func<RpcInboundCall, Task<T>> next)
        {
            if (context.MethodDef.Service.Type != typeof(ICounterService))
                return next;

            return async _ => {
                await Task.Yield();
                throw new InvalidOperationException(nameof(FailingMiddleware));
            };
        }
    }
}
