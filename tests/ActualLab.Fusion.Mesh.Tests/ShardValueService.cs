using ActualLab.Fusion.Operations.Internal;
using MessagePack;

namespace ActualLab.Fusion.Mesh.Tests;

public interface IShardValueService : IComputeService
{
    [ComputeMethod]
    public Task<NodeValue> GetValue(int shardKey, string key, CancellationToken cancellationToken = default);
    public Task<NodeValue> GetValueDirect(int shardKey, string key, CancellationToken cancellationToken = default);

    [RpcMethod(RemoteExecutionMode = RpcRemoteExecutionMode.AwaitForConnection | RpcRemoteExecutionMode.AllowReconnect)]
    public Task<NodeValue> GetValueNoResend(int shardKey, string gate, CancellationToken cancellationToken = default);

    [CommandHandler]
    public Task<NodeValue> SetValue(ShardValueService_Set command, CancellationToken cancellationToken = default);
}

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record ShardValueService_Set(
    [property: DataMember(Order = 0), Key(0)] int ShardKey,
    [property: DataMember(Order = 1), Key(1)] string Key,
    [property: DataMember(Order = 2), Key(2)] string Value,
    [property: DataMember(Order = 3), Key(3)] int ExtraCount = 0
) : ICommand<NodeValue>, IHasShardKey;

[DeferredInvalidationMode(DeferredInvalidationMode.Local)]
public class ShardValueService(IServiceProvider services) : IShardValueService
{
    private readonly ConcurrentDictionary<string, string> _storage = new(StringComparer.Ordinal);

    private MeshHub MeshHub { get; } = services.GetRequiredService<MeshHub>();
    private TestGates Gates { get; } = services.GetRequiredService<TestGates>();
    private ICommander Commander { get; } = services.GetRequiredService<ICommander>();
    private string NodeId => MeshHub.ThisNode.Id.Value;

    public virtual Task<NodeValue> GetValue(int shardKey, string key, CancellationToken cancellationToken = default)
        => Task.FromResult(new NodeValue(NodeId, _storage.GetValueOrDefault(key, "")));

    public virtual Task<NodeValue> GetValueDirect(int shardKey, string key, CancellationToken cancellationToken = default)
        => Task.FromResult(new NodeValue(NodeId, _storage.GetValueOrDefault(key, "")));

    public virtual async Task<NodeValue> GetValueNoResend(
        int shardKey, string gate, CancellationToken cancellationToken = default)
    {
        await Gates[gate].Pass(cancellationToken).ConfigureAwait(false);
        return new NodeValue(NodeId, gate);
    }

    public virtual async Task<NodeValue> SetValue(
        ShardValueService_Set command, CancellationToken cancellationToken = default)
    {
        var value = command.Value;
        _storage[command.Key] = value;
        TransientOperationScope.Require();
        Invalidation.Defer(() => _ = GetValue(command.ShardKey, command.Key, default));

        if (command.ExtraCount > 0) {
            var nextKey = $"next_{command.Key}";
            var nextShardKey = command.ShardKey + 1;
            // The next shard may be owned by another node, so the next command runs as an outermost one
            await Commander.Call(
                new ShardValueService_Set(nextShardKey, nextKey, value, command.ExtraCount - 1),
                isOutermost: true,
                cancellationToken).ConfigureAwait(false);

            var nextValue = await GetValue(nextShardKey, nextKey, cancellationToken).ConfigureAwait(false);
            if (nextValue.Value != value)
                throw new InvalidOperationException(
                    $"GetValue verification failed: expected '{value}', got '{nextValue.Value}'");

            nextValue = await GetValueDirect(nextShardKey, nextKey, cancellationToken).ConfigureAwait(false);
            if (nextValue.Value != value)
                throw new InvalidOperationException(
                    $"GetValueDirect verification failed: expected '{value}', got '{nextValue.Value}'");
        }

        return new NodeValue(NodeId, value);
    }
}

public static class ShardValueMeshExt
{
    public static TestMesh NewShardValueMesh(bool waitingReroutes = false, double reroutingDelay = 0.05)
        => new(configureServices: (node, services) => {
            services.AddSingleton(_ => MeshOptions.Default with {
                DefaultShardScheme = node.Mesh.ShardScheme,
                Services = ImmutableDictionary<Type, ShardScheme?>.Empty
                    .Add(typeof(IMeshTestService), null)
                    .Add(typeof(IShardValueService), null),
            });
            if (waitingReroutes)
                services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
                    RouterFactory = MeshRouter.RouterFactory,
                    ReroutingDelays = RetryDelaySeq.Fixed(reroutingDelay),
                    MaxInboundReroutes = int.MaxValue,
                });
            else
                services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
                    RouterFactory = MeshRouter.RouterFactory,
                    ReroutingDelays = RetryDelaySeq.Fixed(reroutingDelay),
                });
            var fusion = services.AddFusion();
            if (node.IsMember)
                fusion.AddService<IShardValueService, ShardValueService>(RpcServiceMode.Distributed);
            else
                fusion.AddClient<IShardValueService>();
        });

    public static IShardValueService ShardValues(this TestMeshNode node)
        => node.Services.GetRequiredService<IShardValueService>();
}
