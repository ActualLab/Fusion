namespace ActualLab.Fusion.Mesh.Tests;

public class MeshRouterTest(ITestOutputHelper @out) : TestBase(@out)
{
    private const int KeyA = 3;
    private const int KeyB = 7;

    [Fact(Timeout = 60_000)]
    public async Task ClustersShouldRouteByTheirOwnShardKeyResolvers()
    {
        // arrange
        await using var defaultMesh = new TestMesh();
        await using var swappedMesh = new TestMesh(configureServices: ConfigureSwappedResolver);
        foreach (var mesh in new[] { defaultMesh, swappedMesh }) {
            var a = await mesh.AddNode("a");
            var b = await mesh.AddNode("b");
            await mesh.MoveShard(KeyA, a);
            await mesh.MoveShard(KeyB, b);
        }
        var defaultCaller = defaultMesh["a"];
        var swappedCaller = swappedMesh["a"];

        // act
        var defaultKeyA = await defaultCaller.Service.GetDirect(KeyA, "x");
        var defaultKeyB = await defaultCaller.Service.GetDirect(KeyB, "x");
        var swappedKeyA = await swappedCaller.Service.GetDirect(KeyA, "x");
        var swappedKeyB = await swappedCaller.Service.GetDirect(KeyB, "x");

        // assert
        defaultKeyA.NodeId.Should().Be("a");
        defaultKeyB.NodeId.Should().Be("b");
        swappedKeyA.NodeId.Should().Be("b");
        swappedKeyB.NodeId.Should().Be("a");
    }

    [Fact(Timeout = 60_000)]
    public async Task MethodWithUnregisteredFirstArgumentTypeShouldFailToCreateRouter()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: ConfigureUnroutableService);

        // act
        var exception = await Assert.ThrowsAnyAsync<Exception>(async () => {
            var node = await mesh.AddNode("a");
            await node.Services.GetRequiredService<IUnroutableService>().Get(Guid.NewGuid());
        });

        // assert
        var message = exception.ToString();
        message.Should().Contain("no shard key resolver");
        message.Should().Contain(nameof(Guid));
    }

    // Private methods

    private static void ConfigureSwappedResolver(TestMeshNode node, IServiceCollection services)
        => services.AddSingleton(_ => MeshOptions.Default with {
            DefaultShardScheme = node.Mesh.ShardScheme,
            Services = node.IsMember
                ? ImmutableDictionary<Type, ShardScheme?>.Empty
                : ImmutableDictionary<Type, ShardScheme?>.Empty.Add(typeof(IMeshTestService), null),
            ShardKeyResolvers = ShardKeyResolvers.Default.Add<int>(static x => x switch {
                KeyA => KeyB,
                KeyB => KeyA,
                _ => x,
            }),
        });

    private static void ConfigureUnroutableService(TestMeshNode node, IServiceCollection services)
        => services.AddFusion().AddService<IUnroutableService, UnroutableService>(RpcServiceMode.Distributed);

    // Nested types

    public interface IUnroutableService : IComputeService
    {
        public Task<string> Get(Guid id, CancellationToken cancellationToken = default);
    }

    public class UnroutableService : IUnroutableService
    {
        public virtual Task<string> Get(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(id.ToString());
    }
}
