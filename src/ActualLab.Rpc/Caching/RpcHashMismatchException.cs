namespace ActualLab.Rpc.Caching;

/// <summary>
/// Fails an outbound call when just a part of its cached value's hash matches the hash of the actual value,
/// so the call must be repeated to get this value.
/// </summary>
public sealed class RpcHashMismatchException()
    : Exception("The cached value is outdated: its hash matches the actual one only partially.");
