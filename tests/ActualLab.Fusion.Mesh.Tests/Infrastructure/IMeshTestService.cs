using MessagePack;

namespace ActualLab.Fusion.Mesh.Tests;

public interface IMeshTestService : IComputeService
{
    [ComputeMethod]
    public Task<NodeValue> Get(int shardKey, string key, CancellationToken cancellationToken = default);
    public Task<NodeValue> GetDirect(int shardKey, string key, CancellationToken cancellationToken = default);
    // Waits for the gate of this node to open; the call is cancelled once its route changes
    public Task<NodeValue> PassGate(int shardKey, string gate, CancellationToken cancellationToken = default);
    public Task<string> GetNodeId(MeshNodeId nodeId, CancellationToken cancellationToken = default);
    // Streams "{nodeId}:0", then "{nodeId}:1" once the gate of the producing node opens
    public Task<RpcStream<string>> GetStream(int shardKey, string gate, CancellationToken cancellationToken = default);
    public Task<RpcStream<string>> GetNodeStream(
        MeshNodeId nodeId, string gate, CancellationToken cancellationToken = default);

    [CommandHandler]
    public Task<NodeValue> OnSet(MeshTestService_Set command, CancellationToken cancellationToken = default);
}

[DataContract, MessagePackObject]
public sealed partial record NodeValue(
    [property: DataMember(Order = 0), Key(0)] string NodeId,
    [property: DataMember(Order = 1), Key(1)] string Value);

[DataContract, MessagePackObject]
// ReSharper disable once InconsistentNaming
public sealed partial record MeshTestService_Set(
    [property: DataMember(Order = 0), Key(0)] int ShardKey,
    [property: DataMember(Order = 1), Key(1)] string Key,
    [property: DataMember(Order = 2), Key(2)] string Value
) : ICommand<NodeValue>, IHasShardKey;
