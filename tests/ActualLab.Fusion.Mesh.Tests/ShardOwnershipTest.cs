namespace ActualLab.Fusion.Mesh.Tests;

public class ShardOwnershipTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PendingCheckDelay = TimeSpan.FromMilliseconds(300);

    [Fact(Timeout = 60_000)]
    public async Task CallShouldWaitForOwnershipAndCompleteOnceOwned()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureControlledOwner);
        var a = await mesh.AddNode("a");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var owner = GetOwner(a);
        owner.States[0].Value.Status.Should().Be(ShardOwnershipStatus.MappedToThisNode);

        // act
        var call = client.Service.GetDirect(0, "x");
        await Task.Delay(PendingCheckDelay);
        var isCompletedBeforeOwned = call.IsCompleted;
        owner.Own(0);

        // assert
        isCompletedBeforeOwned.Should().BeFalse("a doesn't own the shard yet");
        (await call.WaitAsync(Timeout)).NodeId.Should().Be("a");
    }

    [Fact(Timeout = 60_000)]
    public async Task CallWaitingForOwnershipShouldRerouteWhenShardIsRemapped()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureControlledOwner);
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        await mesh.MoveShard(0, a);
        var call = client.Service.GetDirect(0, "x");
        await Task.Delay(PendingCheckDelay);
        call.IsCompleted.Should().BeFalse("a doesn't own the shard yet");

        // act
        await mesh.MoveShard(0, b);

        // assert
        (await call.WaitAsync(Timeout)).NodeId.Should().Be("b");
    }

    [Fact(Timeout = 60_000)]
    public async Task LostOwnershipShouldCancelTokenChangeRouteAndInvalidateComputed()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureControlledOwner);
        var a = await mesh.AddNode("a");
        await mesh.MoveShard(0, a);
        var owner = GetOwner(a);
        owner.Own(0);
        var ownershipToken = owner.States[0].Value.OwnershipToken;
        var shardRef = a.GetShardRef(0);
        var route = shardRef.Route;
        var computed = await Computed.Capture(() => a.Service.Get(0, "x"));
        computed.Value.NodeId.Should().Be("a");
        computed.IsConsistent().Should().BeTrue();
        ownershipToken.IsCancellationRequested.Should().BeFalse();

        // act
        await owner.Disown(0);

        // assert
        ownershipToken.IsCancellationRequested.Should().BeTrue();
        route.IsChanged.Should().BeTrue();
        shardRef.Route.Should().NotBeSameAs(route);
        shardRef.Node!.Id.Value.Should().Be("a", "the shard is still mapped to a");
        await computed.WhenInvalidated().WaitAsync(Timeout);
        owner.States[0].Value.Status.Should().Be(ShardOwnershipStatus.MappedToThisNode);
    }

    [Fact(Timeout = 60_000)]
    public async Task CallAfterLostOwnershipShouldWaitUntilShardIsOwnedAgain()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureControlledOwner);
        var a = await mesh.AddNode("a");
        await mesh.MoveShard(0, a);
        var owner = GetOwner(a);
        owner.Own(0);
        (await a.Service.GetDirect(0, "x")).NodeId.Should().Be("a");
        await owner.Disown(0);

        // act
        var call = a.Service.GetDirect(0, "x");
        await Task.Delay(PendingCheckDelay);
        var isCompletedBeforeOwned = call.IsCompleted;
        owner.Own(0);

        // assert
        isCompletedBeforeOwned.Should().BeFalse("the shard isn't owned");
        (await call.WaitAsync(Timeout)).NodeId.Should().Be("a");
    }

    // Private methods

    private static ControlledShardOwner GetOwner(TestMeshNode node)
        => (ControlledShardOwner)node.MeshHub.ShardOwners[node.Mesh.ShardScheme];

    private static void ConfigureControlledOwner(TestMeshNode node, IServiceCollection services)
        => services.AddSingleton(_ => MeshOptions.Default with {
            DefaultShardScheme = node.Mesh.ShardScheme,
            Services = node.IsMember
                ? ImmutableDictionary<Type, ShardScheme?>.Empty
                : ImmutableDictionary<Type, ShardScheme?>.Empty.Add(typeof(IMeshTestService), null),
            ShardOwnerFactory = static (meshHub, scheme) => meshHub.ThisNode.Id.Value == "a"
                ? new ControlledShardOwner(meshHub, scheme)
                : new MapShardOwner(meshHub, scheme),
        });

    // Nested types

    // Never owns a shard on its own: the test calls Own/Disown. Mapping follows the mesh state.
    private sealed class ControlledShardOwner(MeshHub meshHub, ShardScheme scheme) : ShardOwner(meshHub, scheme)
    {
        public void Own(int shardIndex)
            => SetOwned(shardIndex);

        public Task Disown(int shardIndex)
            => SetNotOwned(shardIndex, IsMappedToThisNode(MeshHub.Membership.State.Value, shardIndex));

        protected override Task OnMeshStateChanged(MeshState state, CancellationToken cancellationToken)
        {
            var tasks = new List<Task>();
            for (var i = 0; i < States.Count; i++) {
                var isMapped = IsMappedToThisNode(state, i);
                if (States[i].Value.IsOwned) {
                    if (!isMapped)
                        tasks.Add(SetNotOwned(i, isMapped));
                }
                else
                    SetMapped(i, isMapped);
            }
            return Task.WhenAll(tasks);
        }
    }
}
