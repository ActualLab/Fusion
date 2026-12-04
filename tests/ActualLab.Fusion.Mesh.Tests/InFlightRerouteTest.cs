using ActualLab.Testing.Collections;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class InFlightRerouteTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParkedBeforeSideEffectShouldRunSideEffectOnceOnNewNode(bool callFromOwner)
    {
        // arrange
        var log = new SideEffectLog();
        await using var mesh = CreateMesh(log);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        b.Gates["g"].Open();
        var caller = callFromOwner ? a : client;

        // act
        var task = caller.Parking().Work(0, "g", "fx", effectFirst: false);
        await a.Gates["g"].WhenEntered().WaitAsync(Timeout);
        await mesh.MoveShard(0, b);
        var result = await task.WaitAsync(Timeout);

        // assert
        result.NodeId.Should().Be("b");
        await log.WhenCancelled("a").WaitAsync(Timeout);
        log.Effects.Should().Equal("b:fx");
        a.Gates["g"].PassedCount.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParkedAfterSideEffectShouldRunSideEffectOnBothNodes(bool callFromOwner)
    {
        // arrange
        var log = new SideEffectLog();
        await using var mesh = CreateMesh(log);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        b.Gates["g"].Open();
        var caller = callFromOwner ? a : client;

        // act
        var task = caller.Parking().Work(0, "g", "fx", effectFirst: true);
        await a.Gates["g"].WhenEntered().WaitAsync(Timeout);
        await mesh.MoveShard(0, b);
        var result = await task.WaitAsync(Timeout);

        // assert
        result.NodeId.Should().Be("b");
        log.Effects.Should().BeEquivalentTo("a:fx", "b:fx");
    }

    [Fact]
    public async Task ParkedComputeCallShouldCompleteOnOldNodeAndGetInvalidated()
    {
        // arrange
        var log = new SideEffectLog();
        await using var mesh = CreateMesh(log);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        await mesh.MoveShard(0, a);
        b.Gates["g"].Open();

        // act
        var captureTask = Computed.Capture(() => a.Parking().Get(0, "g"));
        await a.Gates["g"].WhenEntered().WaitAsync(Timeout);
        await mesh.MoveShard(0, b);
        a.Gates["g"].Open();
        var computed = await captureTask.AsTask().WaitAsync(Timeout);

        // assert
        computed.Value.NodeId.Should().Be("a");
        await computed.WhenInvalidated().WaitAsync(Timeout);
        (await a.Parking().Get(0, "g").WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact]
    public async Task ClientComputedShouldBeInvalidatedWhenShardMoves()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var computed = await Computed.Capture(() => client.Service.Get(0, "k"));
        computed.Value.NodeId.Should().Be("a");

        // act
        await mesh.MoveShard(0, b);
        await computed.WhenInvalidated().WaitAsync(Timeout);
        var updated = await computed.Update().AsTask().WaitAsync(Timeout);

        // assert
        updated.Value.NodeId.Should().Be("b");
        updated.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task LocalComputedShouldBeInvalidatedWhenShardMovesAway()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        await mesh.MoveShard(0, a);
        var computed = await Computed.Capture(() => a.Service.Get(0, "k"));
        computed.Value.NodeId.Should().Be("a");
        computed.IsConsistent().Should().BeTrue();

        // act
        await mesh.MoveShard(0, b);

        // assert
        await computed.WhenInvalidated().WaitAsync(Timeout);
        (await a.Service.Get(0, "k")).NodeId.Should().Be("b");
    }

    [Fact]
    public async Task OnlyInvalidationOnCurrentNodeShouldReachClient()
    {
        // arrange
        await using var mesh = new TestMesh();
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var oldOnA = await Computed.Capture(() => a.Service.Get(0, "k"));
        var oldOnClient = await Computed.Capture(() => client.Service.Get(0, "k"));
        oldOnClient.Value.NodeId.Should().Be("a");
        await mesh.MoveShard(0, b);
        await oldOnClient.WhenInvalidated().WaitAsync(Timeout);
        var onB = await Computed.Capture(() => b.Service.Get(0, "k"));
        var onClient = await Computed.Capture(() => client.Service.Get(0, "k"));
        onClient.Value.NodeId.Should().Be("b");

        // act & assert
        oldOnA.Invalidate();
        await Task.Delay(300);
        onClient.IsConsistent().Should().BeTrue();

        onB.Invalidate();
        await onClient.WhenInvalidated().WaitAsync(Timeout);
    }

    [Fact]
    public async Task QuickRoundTripShouldCompleteEachCallOnceAndNotLeakPeers()
    {
        // arrange
        const int callCount = 5;
        var log = new SideEffectLog();
        await using var mesh = CreateMesh(log);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        a.Gates["warmup"].Open();
        await client.Parking().Work(0, "warmup", "warmup", effectFirst: false).WaitAsync(Timeout);
        var peerCounts = mesh.Nodes.ToDictionary(x => x, x => GetPeerCount(x));
        var shardRef = client.GetShardRef(0);
        var version = shardRef.Route.Version;

        // act
        var tasks = Enumerable.Range(0, callCount)
            .Select(i => client.Parking().Work(0, "g", $"fx{i}", effectFirst: false))
            .ToArray();
        await a.Gates["g"].WhenEntered(callCount).WaitAsync(Timeout);
        await mesh.MoveShard(0, b);
        await mesh.MoveShard(0, a);
        a.Gates["g"].Open();
        var results = await Task.WhenAll(tasks).WaitAsync(Timeout);

        // assert
        results.Should().OnlyContain(x => x.NodeId == "a");
        results.Select(x => x.Value).Should().BeEquivalentTo(Enumerable.Range(0, callCount).Select(i => $"fx{i}"));
        log.Effects.Where(x => x != "a:warmup").Should()
            .BeEquivalentTo(Enumerable.Range(0, callCount).Select(i => $"a:fx{i}"));
        shardRef.Route.Version.Should().BeGreaterThanOrEqualTo(version + 2);

        // Server peers are excluded: a server peer of a dropped client peer stays until its shutdown timeout
        foreach (var (node, baseline) in peerCounts) {
            var settled = await WhenTrue(() => GetClientPeers(node).Count(x => x.Key.IsChanged) == 0
                && GetClientPeers(node).Length <= baseline + 1);
            settled.Should().BeTrue($"{node} has no client peers of changed routes: {DumpPeers(node)}");
        }
    }

    // Private methods

    private static TestMesh CreateMesh(SideEffectLog log)
        => new(configureServices: (node, services) => {
            services.AddSingleton(log);
            services.AddSingleton(_ => MeshOptions.Default with {
                DefaultShardScheme = node.Mesh.ShardScheme,
                Services = ImmutableDictionary<Type, ShardScheme?>.Empty
                    .Add(typeof(IMeshTestService), null)
                    .Add(typeof(IParkingService), null),
            });
            var fusion = services.AddFusion();
            if (node.IsMember)
                fusion.AddService<IParkingService, ParkingService>(RpcServiceMode.Distributed);
            else
                fusion.AddClient<IParkingService>();
        });

    private static int GetPeerCount(TestMeshNode node)
        => GetClientPeers(node).Length;

    private static KeyValuePair<RpcRoute, RpcPeer>[] GetClientPeers(TestMeshNode node)
        => node.RpcHub.InternalServices.Peers.Where(x => x.Value is RpcClientPeer).ToArray();

    private static string DumpPeers(TestMeshNode node)
        => string.Join("; ", node.RpcHub.InternalServices.Peers.Select(x =>
            $"{x.Key} v{x.Key.Version} => {x.Value} [{x.Value.GetType().Name}] "
            + $"changed={x.Key.IsChanged} disposed={x.Value.WhenDisposed is not null}"));

    private static async Task<bool> WhenTrue(Func<bool> predicate)
    {
        using var cts = new CancellationTokenSource(Timeout);
        while (!predicate.Invoke()) {
            if (cts.IsCancellationRequested)
                return false;

            await Task.Delay(20);
        }
        return true;
    }
}

public static class ParkingTestMeshNodeExt
{
    public static IParkingService Parking(this TestMeshNode node)
        => node.Services.GetRequiredService<IParkingService>();
}

public sealed class SideEffectLog
{
    private readonly ConcurrentQueue<string> _effects = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _cancellations = new(StringComparer.Ordinal);

    public string[] Effects => _effects.ToArray();

    public void AddEffect(string nodeId, string effect)
        => _effects.Enqueue($"{nodeId}:{effect}");

    public void AddCancellation(string nodeId)
        => GetCancellation(nodeId).TrySetResult();

    public Task WhenCancelled(string nodeId)
        => GetCancellation(nodeId).Task;

    private TaskCompletionSource GetCancellation(string nodeId)
        => _cancellations.GetOrAdd(nodeId, static _ => TaskCompletionSourceExt.New());
}

public interface IParkingService : IComputeService
{
    [ComputeMethod]
    public Task<NodeValue> Get(int shardKey, string gate, CancellationToken cancellationToken = default);
    public Task<NodeValue> Work(
        int shardKey, string gate, string effect, bool effectFirst, CancellationToken cancellationToken = default);
}

public class ParkingService(IServiceProvider services) : IParkingService
{
    private MeshHub MeshHub { get; } = services.GetRequiredService<MeshHub>();
    private TestGates Gates { get; } = services.GetRequiredService<TestGates>();
    private SideEffectLog Log { get; } = services.GetRequiredService<SideEffectLog>();
    private string NodeId => MeshHub.ThisNode.Id.Value;

    public virtual async Task<NodeValue> Get(int shardKey, string gate, CancellationToken cancellationToken = default)
    {
        await Gates[gate].Pass(cancellationToken).ConfigureAwait(false);
        return new NodeValue(NodeId, gate);
    }

    public virtual async Task<NodeValue> Work(
        int shardKey, string gate, string effect, bool effectFirst, CancellationToken cancellationToken = default)
    {
        if (effectFirst)
            Log.AddEffect(NodeId, effect);
        try {
            await Gates[gate].Pass(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) {
            Log.AddCancellation(NodeId);
            throw;
        }
        if (!effectFirst)
            Log.AddEffect(NodeId, effect);
        return new NodeValue(NodeId, effect);
    }
}
