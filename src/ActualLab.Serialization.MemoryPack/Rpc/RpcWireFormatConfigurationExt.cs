using ActualLab.Serialization;

namespace ActualLab.Rpc;

/// <summary>
/// <see cref="RpcWireFormatConfiguration"/> extensions adding the MemoryPack formats.
/// </summary>
public static class RpcWireFormatConfigurationExt
{
    // Adds "mempack5", "mempack6", "mempack7" and their compact ("c") versions;
    // AddCompressedVariants adds their compressed variants
    public static void AddMemoryPack(this RpcWireFormatConfiguration formats)
        => formats.Add(RpcMemoryPackWireFormats.All);
}
