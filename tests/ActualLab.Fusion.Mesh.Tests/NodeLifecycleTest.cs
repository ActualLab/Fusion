using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class NodeLifecycleTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task GracefulStopShouldNotFailCallsUnderLoad()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var c = await mesh.AddNode("c");
        var client = await mesh.AddClient();
        using var cts = new CancellationTokenSource();
        var failures = new ConcurrentQueue<Exception>();
        var lateNodeIds = new ConcurrentQueue<string>();
        var completedCount = 0;
        var isStopped = false;
        var shardCount = mesh.ShardScheme.ShardCount;
        var loops = new[] { client, b, client, b }
            .Select((caller, loopIndex) => Task.Run(async () => {
                for (var i = loopIndex; !cts.IsCancellationRequested; i++) {
                    var isLate = Volatile.Read(ref isStopped);
                    try {
                        var result = await caller.Service.GetDirect(i % shardCount, "x").WaitAsync(Timeout);
                        if (isLate)
                            lateNodeIds.Enqueue(result.NodeId);
                        Interlocked.Increment(ref completedCount);
                    }
                    catch (Exception e) {
                        failures.Enqueue(e);
                    }
                }
            }))
            .ToList();
        await WaitUntil(() => Volatile.Read(ref completedCount) >= 50);

        // act
        await mesh.StopGracefully(a);
        Volatile.Write(ref isStopped, true);
        var countAfterStop = Volatile.Read(ref completedCount);
        await WaitUntil(() => Volatile.Read(ref completedCount) >= countAfterStop + 100);
        await cts.CancelAsync();
        await Task.WhenAll(loops).WaitAsync(Timeout);

        // assert
        failures.Should().BeEmpty();
        lateNodeIds.Should().NotBeEmpty();
        lateNodeIds.Should().NotContain("a");
    }

    [Fact]
    public async Task GracefulStopShouldRerouteParkedCall()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardIndex = GetShardOn(mesh, a);
        var callTask = client.Service.PassGate(shardIndex, "g");
        await a.Gates["g"].WhenEntered().WaitAsync(Timeout);

        // act
        await mesh.StopGracefully(a);
        var newOwner = mesh.GetShardOwner(shardIndex);
        await newOwner.Gates["g"].WhenEntered().WaitAsync(Timeout);
        newOwner.Gates["g"].Open();
        var result = await callTask.WaitAsync(Timeout);

        // assert
        newOwner.Id.Value.Should().Be("b");
        result.NodeId.Should().Be("b");
        (await client.Service.GetDirect(shardIndex, "x").WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact]
    public async Task CrashedNodeCallShouldStayPendingUntilNodeIsRemoved()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardIndex = GetShardOn(mesh, a);
        var callTask = client.Service.PassGate(shardIndex, "g");
        await a.Gates["g"].WhenEntered().WaitAsync(Timeout);

        // act
        await mesh.Crash(a);
        await Task.Delay(300);
        var isCompletedBeforeRemoval = callTask.IsCompleted;
        await mesh.RemoveNode(a);
        await b.Gates["g"].WhenEntered().WaitAsync(Timeout);
        b.Gates["g"].Open();
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isCompletedBeforeRemoval.Should().BeFalse();
        result.NodeId.Should().Be("b");
        a.Gates["g"].EnteredCount.Should().Be(1);
    }

    [Fact]
    public async Task RemovedNodeShouldNeverBeDialed()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: NodeTestSetup.Configure());
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardIndex = GetShardOn(mesh, a);
        var shardRef = client.GetShardRef(shardIndex);
        shardRef.Route.Node.Should().Be(a.MeshNode);
        await mesh.RemoveNode(a);

        // act
        var result = await client.Service.GetDirect(shardIndex, "x").WaitAsync(Timeout);

        // assert
        result.NodeId.Should().Be("b");
        client.DialLog().Endpoints.Should().NotBeEmpty();
        client.DialLog().Endpoints.Should().NotContain(a.Endpoint);
    }

    [Fact]
    public async Task ReplacedNodeWithNewEndpointShouldRerunCallAndInvalidateComputed()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardIndex = GetShardOn(mesh, b);
        var shardRef = client.GetShardRef(shardIndex);
        var computed = await Computed.Capture(() => client.Service.Get(shardIndex, "x"));
        computed.Value.NodeId.Should().Be("b");
        var callTask = client.Service.PassGate(shardIndex, "g");
        await b.Gates["g"].WhenEntered().WaitAsync(Timeout);
        var oldRoute = shardRef.Route;

        // act
        var newB = await mesh.Restart(b, keepEndpoint: false);
        await newB.Gates["g"].WhenEntered().WaitAsync(Timeout);
        newB.Gates["g"].Open();
        var result = await callTask.WaitAsync(Timeout);
        await computed.WhenInvalidated().WaitAsync(Timeout);

        // assert
        result.NodeId.Should().Be("b");
        newB.Endpoint.Should().NotBe(b.Endpoint);
        oldRoute.IsChanged.Should().BeTrue();
        client.GetShardRef(shardIndex).Should().BeSameAs(shardRef);
        shardRef.Route.Version.Should().BeGreaterThan(oldRoute.Version);
        shardRef.Node!.Endpoint.Should().Be(newB.Endpoint);
        (await client.Service.Get(shardIndex, "x").WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact]
    public async Task RestartedNodeWithSameEndpointShouldInvalidateComputedAndResendCall()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardIndex = GetShardOn(mesh, b);
        var shardRef = client.GetShardRef(shardIndex);
        var computed = await Computed.Capture(() => client.Service.Get(shardIndex, "x"));
        var callTask = client.Service.PassGate(shardIndex, "g");
        await b.Gates["g"].WhenEntered().WaitAsync(Timeout);
        var oldRoute = shardRef.Route;

        // act
        var newB = await mesh.Restart(b, keepEndpoint: true);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        await newB.Gates["g"].WhenEntered().WaitAsync(Timeout);
        newB.Gates["g"].Open();
        var result = await callTask.WaitAsync(Timeout);

        // assert
        result.NodeId.Should().Be("b");
        newB.Endpoint.Should().Be(b.Endpoint);
        oldRoute.IsChanged.Should().BeFalse();
        shardRef.Route.Should().BeSameAs(oldRoute);
        (await client.Service.Get(shardIndex, "x").WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact]
    public async Task ReplacingNodeWithAnotherIdShouldRemapShardsAndFailNodeRef()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: NodeTestSetup.Configure());
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardCount = mesh.ShardScheme.ShardCount;
        var shardsOnB = Enumerable.Range(0, shardCount).Where(i => IsShardOn(mesh, i, b)).ToList();
        shardsOnB.Should().NotBeEmpty();
        var shardRefs = shardsOnB.Select(client.GetShardRef).ToList();
        var oldVersions = shardRefs.Select(x => x.Route.Version).ToList();
        (await client.NodeService().GetNodeId(b.Id).WaitAsync(Timeout)).Should().Be("b");

        // act
        var c = await mesh.AddNode("c");
        await mesh.RemoveNode(b);

        // assert
        foreach (var (shardIndex, shardRef, oldVersion) in shardsOnB.Zip(shardRefs, oldVersions)) {
            var result = await client.Service.GetDirect(shardIndex, "x").WaitAsync(Timeout);
            result.NodeId.Should().BeOneOf("a", "c");
            client.GetShardRef(shardIndex).Should().BeSameAs(shardRef);
            shardRef.Route.Version.Should().BeGreaterThan(oldVersion);
        }
        await Assert.ThrowsAsync<MeshNodeGoneException>(() => client.NodeService().GetNodeId(b.Id).WaitAsync(Timeout));
        (await client.NodeService().GetNodeId(c.Id).WaitAsync(Timeout)).Should().Be("c");
    }

    [Fact]
    public async Task AddingNodeShouldChangeRoutesOfRemappedShardsOnly()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardCount = mesh.ShardScheme.ShardCount;
        var oldNodeIds = new string[shardCount];
        var oldRoutes = new RpcRoute[shardCount];
        var oldPeers = new RpcPeer[shardCount];
        for (var i = 0; i < shardCount; i++) {
            var shardRef = client.GetShardRef(i);
            (await client.Service.GetDirect(i, "x").WaitAsync(Timeout)).NodeId.Should().Be(shardRef.Node!.Id.Value);
            oldNodeIds[i] = shardRef.Node!.Id.Value;
            oldRoutes[i] = shardRef.Route;
            oldPeers[i] = client.RpcHub.GetPeer(shardRef);
        }

        // act
        await mesh.AddNode("c");

        // assert
        var changedCount = 0;
        for (var i = 0; i < shardCount; i++) {
            var shardRef = client.GetShardRef(i);
            var newNodeId = mesh.GetShardNode(i)!.Id.Value;
            if (newNodeId != oldNodeIds[i]) {
                changedCount++;
                oldRoutes[i].IsChanged.Should().BeTrue($"shard #{i} moved");
                shardRef.Route.Version.Should().BeGreaterThan(oldRoutes[i].Version, $"shard #{i} moved");
                client.RpcHub.GetPeer(shardRef).Should().NotBeSameAs(oldPeers[i], $"shard #{i} moved");
            }
            else {
                oldRoutes[i].IsChanged.Should().BeFalse($"shard #{i} stayed");
                shardRef.Route.Should().BeSameAs(oldRoutes[i], $"shard #{i} stayed");
                client.RpcHub.GetPeer(shardRef).Should().BeSameAs(oldPeers[i], $"shard #{i} stayed");
            }
            (await client.Service.GetDirect(i, "x").WaitAsync(Timeout)).NodeId.Should().Be(newNodeId);
        }
        changedCount.Should().BeInRange(1, shardCount - 1);
    }

    [Fact]
    public async Task CallShouldWaitForFirstNodeWithRole()
    {
        // arrange
        await using var mesh = new TestMesh();
        var client = await mesh.AddClient();

        // act
        var callTask = client.Service.GetDirect(0, "x");
        await Task.Delay(300);
        var isCompletedBeforeAdd = callTask.IsCompleted;
        await mesh.AddNode("a");
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isCompletedBeforeAdd.Should().BeFalse();
        result.NodeId.Should().Be("a");
    }

    [Fact]
    public async Task CutLinkShouldDelayCallUntilHeal()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: NodeTestSetup.Configure());
        var a = await mesh.AddNode("a");
        var client = await mesh.AddClient();
        var shardRef = client.GetShardRef(0);
        var route = shardRef.Route;
        mesh.Network.Cut(client.Endpoint, a.Endpoint);

        // act
        var callTask = client.Service.GetDirect(0, "x");
        await Task.Delay(300);
        var isCompletedBeforeHeal = callTask.IsCompleted;
        var dialCountBeforeHeal = client.DialLog().Endpoints.Length;
        mesh.Network.Heal(client.Endpoint, a.Endpoint);
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isCompletedBeforeHeal.Should().BeFalse();
        dialCountBeforeHeal.Should().BeGreaterThan(0, "the client keeps trying to connect");
        result.NodeId.Should().Be("a");
        shardRef.Route.Should().BeSameAs(route);
        route.IsChanged.Should().BeFalse();
    }

    [Fact]
    public async Task CutLinkShouldDelayInFlightCallUntilHealWithoutReroute()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var client = await mesh.AddClient();
        var shardRef = client.GetShardRef(0);
        var route = shardRef.Route;
        var callTask = client.Service.PassGate(0, "g");
        await a.Gates["g"].WhenEntered().WaitAsync(Timeout);

        // act
        mesh.Network.Cut(client.Endpoint, a.Endpoint);
        a.Gates["g"].Open();
        await Task.Delay(300);
        var isCompletedBeforeHeal = callTask.IsCompleted;
        mesh.Network.Heal(client.Endpoint, a.Endpoint);
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isCompletedBeforeHeal.Should().BeFalse();
        result.NodeId.Should().Be("a");
        shardRef.Route.Should().BeSameAs(route);
        route.IsChanged.Should().BeFalse();
    }

    [Fact]
    public async Task ManyMembershipChangesShouldKeepRefsAndRemoveOldPeers()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var shardCount = mesh.ShardScheme.ShardCount;
        var shardRefs = Enumerable.Range(0, shardCount).Select(client.GetShardRef).ToList();
        var routes = new HashSet<RpcRoute>();

        // act
        for (var i = 0; i < 100; i++) {
            await mesh.Update(i % 2 == 0 ? x => x.WithoutNode(b.Id) : x => x.WithNode(b.MeshNode));
            for (var shardIndex = 0; shardIndex < shardCount; shardIndex++) {
                var result = await client.Service.GetDirect(shardIndex, "x").WaitAsync(Timeout);
                result.NodeId.Should().Be(mesh.GetShardNode(shardIndex)!.Id.Value);
                routes.Add(shardRefs[shardIndex].Route);
            }
        }

        // assert
        for (var shardIndex = 0; shardIndex < shardCount; shardIndex++)
            client.GetShardRef(shardIndex).Should().BeSameAs(shardRefs[shardIndex]);
        client.MeshHub.RpcRefs.All.Should().HaveCount(shardCount);
        routes.Count.Should().BeGreaterThan(shardCount * 10, "the routes were changing");
        var currentRoutes = shardRefs.Select(x => x.Route).ToHashSet();
        var oldRoutes = routes.Where(x => !currentRoutes.Contains(x)).ToList();
        oldRoutes.Should().NotBeEmpty();
        await WaitUntil(() => oldRoutes.All(x => !client.RpcHub.TryGetPeer(x, out _)));
        currentRoutes.Count(x => client.RpcHub.TryGetPeer(x, out _)).Should().Be(shardCount);
    }

    // Private methods

    private static bool IsShardOn(TestMesh mesh, int shardIndex, TestMeshNode node)
        => mesh.GetShardNode(shardIndex)!.Id == node.Id;

    private static int GetShardOn(TestMesh mesh, TestMeshNode node)
        => Enumerable.Range(0, mesh.ShardScheme.ShardCount).First(i => IsShardOn(mesh, i, node));

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!condition.Invoke())
            await Task.Delay(20, cts.Token).ConfigureAwait(false);
    }
}
