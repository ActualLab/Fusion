namespace ActualLab.Fusion.Mesh.Tests;

public class MeshTestService(IServiceProvider services) : IMeshTestService
{
    private readonly ConcurrentDictionary<string, string> _storage = new(StringComparer.Ordinal);

    private MeshHub MeshHub { get; } = services.GetRequiredService<MeshHub>();
    private TestGates Gates { get; } = services.GetRequiredService<TestGates>();
    private string NodeId => MeshHub.ThisNode.Id.Value;

    public virtual Task<NodeValue> Get(int shardKey, string key, CancellationToken cancellationToken = default)
        => Task.FromResult(new NodeValue(NodeId, _storage.GetValueOrDefault(key, "")));

    public virtual Task<NodeValue> GetDirect(int shardKey, string key, CancellationToken cancellationToken = default)
        => Task.FromResult(new NodeValue(NodeId, _storage.GetValueOrDefault(key, "")));

    public virtual async Task<NodeValue> PassGate(
        int shardKey, string gate, CancellationToken cancellationToken = default)
    {
        await Gates[gate].Pass(cancellationToken).ConfigureAwait(false);
        return new NodeValue(NodeId, gate);
    }

    public virtual Task<string> GetNodeId(MeshNodeId nodeId, CancellationToken cancellationToken = default)
        => Task.FromResult(NodeId);

    public virtual Task<RpcStream<string>> GetStream(
        int shardKey, string gate, CancellationToken cancellationToken = default)
        => Task.FromResult(new RpcStream<string>(Produce(gate)));

    public virtual Task<RpcStream<string>> GetNodeStream(
        MeshNodeId nodeId, string gate, CancellationToken cancellationToken = default)
        => Task.FromResult(new RpcStream<string>(Produce(gate)));

    public virtual Task<NodeValue> OnSet(MeshTestService_Set command, CancellationToken cancellationToken = default)
    {
        if (Invalidation.IsActive) {
            _ = Get(command.ShardKey, command.Key, default);
            return Task.FromResult<NodeValue>(null!);
        }

        _storage[command.Key] = command.Value;
        return Task.FromResult(new NodeValue(NodeId, command.Value));
    }

    // Private methods

    private async IAsyncEnumerable<string> Produce(
        string gate, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return $"{NodeId}:0";

        await Gates[gate].Pass(cancellationToken).ConfigureAwait(false);
        yield return $"{NodeId}:1";
    }
}
