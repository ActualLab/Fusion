namespace ActualLab.Fusion.Mesh;

/// <summary>
/// Thrown when a call targets a node that isn't a member of the mesh. It's a terminal
/// <see cref="RpcReconnectFailedException"/>: the peer stops, and so do the calls queued on it.
/// </summary>
[Serializable]
public class MeshNodeGoneException : RpcReconnectFailedException
{
    public MeshNodeGoneException()
        : this((string?)null) { }
    public MeshNodeGoneException(MeshNodeId nodeId)
        : base($"Mesh node '{nodeId}' is gone.") { }
    public MeshNodeGoneException(string? message) : base(message) { }
    public MeshNodeGoneException(Exception? innerException) : base(innerException) { }
    public MeshNodeGoneException(string? message, Exception? innerException) : base(message, innerException) { }
}
