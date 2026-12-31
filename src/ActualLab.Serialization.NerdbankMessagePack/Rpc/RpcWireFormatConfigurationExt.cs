using ActualLab.Serialization;

namespace ActualLab.Rpc;

/// <summary>
/// <see cref="RpcWireFormatConfiguration"/> extensions adding the Nerdbank.MessagePack formats.
/// </summary>
public static class RpcWireFormatConfigurationExt
{
    // Adds "nmsgpack6", "nmsgpack7" and their compact ("c") versions;
    // AddCompressedVariants adds their compressed variants
    public static void AddNerdbankMessagePack(this RpcWireFormatConfiguration formats)
        => formats.Add(RpcNerdbankWireFormats.All);
}
