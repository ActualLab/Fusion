using ActualLab.DependencyInjection;
using ActualLab.Rpc;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

[Trait("Category", "Rpc")]
public class RpcTestNetworkTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task CallShouldReachOtherHub()
    {
        // arrange
        var network = new RpcTestNetwork();
        await using var b = CreateNode(network, "B", "B");
        await using var a = CreateNode(network, "A", "B");

        // act
        var result = await a.GetService().GetNodeName().WaitAsync(Timeout);

        // assert
        result.Should().Be("B");
        network.GetHub("B").Should().BeSameAs(b.Hub);
    }

    [Fact]
    public async Task CutShouldMakeCallWaitUntilHeal()
    {
        // arrange
        var network = new RpcTestNetwork();
        await using var b = CreateNode(network, "B", "B");
        await using var a = CreateNode(network, "A", "B");
        (await a.GetService().GetNodeName().WaitAsync(Timeout)).Should().Be("B");

        // act
        network.Cut("A", "B");
        var callTask = a.GetService().GetNodeName();
        await Task.Delay(500);
        var isCompletedWhileCut = callTask.IsCompleted;
        network.Heal("A", "B");
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isCompletedWhileCut.Should().BeFalse();
        network.IsCut("A", "B").Should().BeFalse();
        result.Should().Be("B");
    }

    [Fact]
    public async Task CutShouldBeSymmetric()
    {
        // arrange
        var network = new RpcTestNetwork();

        // act
        network.Cut("B", "A");

        // assert
        network.IsCut("A", "B").Should().BeTrue();
        network.IsCut("B", "A").Should().BeTrue();
        network.IsCut("A", "C").Should().BeFalse();
        network.Heal("A", "B");
        network.IsCut("B", "A").Should().BeFalse();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RemoveHostShouldCompleteConnectionsAndReAddedHostShouldServeCalls()
    {
        // arrange
        var network = new RpcTestNetwork();
        var b1 = CreateNode(network, "B", "B", "B1");
        await using var a = CreateNode(network, "A", "B");
        (await a.GetService().GetNodeName().WaitAsync(Timeout)).Should().Be("B1");
        var connectionState = a.Hub.GetClientPeer(a.TargetRef).ConnectionState.Value;

        // act
        var isRemoved = network.RemoveHost("B");
        await connectionState.WhenDisconnected.WaitAsync(Timeout);
        await b1.DisposeAsync();
        var callTask = a.GetService().GetNodeName();
        await Task.Delay(300);
        var isCompletedWhileRemoved = callTask.IsCompleted;
        await using var b2 = CreateNode(network, "B", "B", "B2");
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isRemoved.Should().BeTrue();
        network.RemoveHost("unknown").Should().BeFalse();
        isCompletedWhileRemoved.Should().BeFalse();
        result.Should().Be("B2");
    }

    [Fact]
    public async Task AddHostShouldFailForTakenName()
    {
        // arrange
        var network = new RpcTestNetwork();
        await using var b = CreateNode(network, "B", "B");
        await using var other = CreateNode(null, "B", "B");

        // act & assert
        Assert.Throws<InvalidOperationException>(() => network.AddHost("B", other.Hub));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task NullHostShouldParkConnectUntilPeerStops()
    {
        // arrange
        var network = new RpcTestNetwork();
        await using var b = CreateNode(network, "B", "B");
        var a = CreateNode(network, "A", "B", hostResolver: _ => null);

        // act
        var callTask = a.GetService().GetNodeName();
        await Task.Delay(500);
        var isCompletedWhileParked = callTask.IsCompleted;
        var isConnectedWhileParked = a.Hub.GetClientPeer(a.TargetRef).ConnectionState.Value.IsConnected();
        await a.DisposeAsync();

        // assert
        isCompletedWhileParked.Should().BeFalse();
        isConnectedWhileParked.Should().BeFalse();
        await Assert.ThrowsAnyAsync<Exception>(() => callTask.WaitAsync(Timeout));
    }

    // Private methods

    private Node CreateNode(
        RpcTestNetwork? network,
        string hostName,
        string targetHostName,
        string? nodeName = null,
        Func<RpcClientPeer, string?>? hostResolver = null)
    {
        var targetRef = RpcRef.NewClient(targetHostName);
        var services = new ServiceCollection();
        services.AddSingleton<TestServiceProviderTag>();
        var rpc = services.AddRpc();
        rpc.AddTestNetworkClient(network ?? new RpcTestNetwork(), _ => RpcTestNetworkClientOptions.Default with {
            HostName = hostName,
            HostResolver = hostResolver ?? RpcTestNetworkClientOptions.Default.HostResolver,
        });
        services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = _ => _ => hostName == targetHostName ? RpcRef.Local : targetRef,
        });
        services.AddSingleton(new NodeName(nodeName ?? hostName));
        rpc.AddDistributedService<INodeService, NodeService>();
        var serviceProvider = services.BuildServiceProvider();
        var hub = serviceProvider.RpcHub();
        if (network is not null)
            network.AddHost(hostName, hub);
        return new Node(serviceProvider, hub, targetRef);
    }

    // Nested types

    public sealed record NodeName(string Value);

    private sealed class Node(ServiceProvider serviceProvider, RpcHub hub, RpcRef targetRef) : IAsyncDisposable
    {
        public RpcHub Hub { get; } = hub;
        public RpcRef TargetRef { get; } = targetRef;

        public INodeService GetService()
            => serviceProvider.GetRequiredService<INodeService>();

        public ValueTask DisposeAsync()
            => serviceProvider.DisposeAsync();
    }

    public interface INodeService : IRpcService
    {
        Task<string> GetNodeName(CancellationToken cancellationToken = default);
    }

    public class NodeService(NodeName nodeName) : INodeService
    {
        public virtual Task<string> GetNodeName(CancellationToken cancellationToken = default)
            => Task.FromResult(nodeName.Value);
    }
}
