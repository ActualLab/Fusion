using ActualLab.Interception.Serialization;
using ActualLab.Rpc.Serialization;

// ReSharper disable InconsistentNaming

namespace ActualLab.Rpc;

/// <summary>
/// The <see cref="RpcWireFormat"/>s of ActualLab.Rpc. MemoryPack, Newtonsoft.Json and
/// Nerdbank.MessagePack formats are provided by their own packages.
/// </summary>
public static class RpcDefaultWireFormats
{
    // "json5" - System.Text.Json
    public static readonly RpcWireFormat SystemJsonV5 = new("json5",
        () => new TextArgumentListSerializer(SystemJsonSerializer.Default),
        peer => new RpcTextMessageSerializerV3(peer),
        DataFormat.Text);
    // "json5np" - System.Text.Json, no polymorphism
    public static readonly RpcWireFormat SystemJsonV5NP = new("json5np",
        () => new TextArgumentListSerializerNP(SystemJsonSerializer.Default),
        peer => new RpcTextMessageSerializerV3(peer),
        DataFormat.Text);

    // "json7" - System.Text.Json, supports binary headers
    public static readonly RpcWireFormat SystemJsonV7 = new("json7",
        () => new TextArgumentListSerializer(SystemJsonSerializer.Default),
        peer => new RpcTextMessageSerializerV7(peer),
        DataFormat.Text);
    // "json7np" - System.Text.Json, supports binary headers, no polymorphism
    public static readonly RpcWireFormat SystemJsonV7NP = new("json7np",
        () => new TextArgumentListSerializerNP(SystemJsonSerializer.Default),
        peer => new RpcTextMessageSerializerV7(peer),
        DataFormat.Text);

    // "msgpack5" - MessagePack (legacy)
    public static readonly RpcWireFormat MessagePackV5 = new("msgpack5",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV4(peer),
        DataFormat.Bytes);
    public static readonly RpcWireFormat MessagePackV5C = new("msgpack5c",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV4Compact(peer),
        DataFormat.Bytes);

    // "msgpack6" - MessagePack (previous version)
    public static readonly RpcWireFormat MessagePackV6 = new("msgpack6",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV5(peer),
        DataFormat.Bytes);
    public static readonly RpcWireFormat MessagePackV6C = new("msgpack6c",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV5Compact(peer),
        DataFormat.Bytes);

    // "msgpack7" - MessagePack (current), supports binary headers, and its envelope is smaller
    public static readonly RpcWireFormat MessagePackV7 = new("msgpack7",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV7(peer),
        DataFormat.Bytes);
    public static readonly RpcWireFormat MessagePackV7C = new("msgpack7c",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV7(peer, isCompact: true),
        DataFormat.Bytes);
    // "msgpack7cp" - "msgpack7c" that sends just 2 bytes of a cached value's hash (p = partial hash).
    // It moves ~7 bytes per revalidated value from requests to responses, which is good for mobile clients.
    public static readonly RpcWireFormat MessagePackV7CP = new("msgpack7cp",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.Default),
        peer => new RpcByteMessageSerializerV7(peer, isCompact: true),
        DataFormat.Bytes) { HashPrefixSize = 2 };

    // "msgpack6k", "msgpack6ck", "msgpack7k", "msgpack7ck" - keyed MessagePack:
    // the [MessagePackObject] / [DataContract] types of your app are string-keyed maps,
    // so e.g. a TypeScript client reads them by member name rather than [Key(N)].
    // Not in the default set (add them with f.AddKeyedMessagePack()); they don't work under NativeAOT.
    public static readonly RpcWireFormat MessagePackV6K = new("msgpack6k",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.DefaultKeyed),
        peer => new RpcByteMessageSerializerV5(peer),
        DataFormat.Bytes);
    public static readonly RpcWireFormat MessagePackV6CK = new("msgpack6ck",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.DefaultKeyed),
        peer => new RpcByteMessageSerializerV5Compact(peer),
        DataFormat.Bytes);
    public static readonly RpcWireFormat MessagePackV7K = new("msgpack7k",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.DefaultKeyed),
        peer => new RpcByteMessageSerializerV7(peer),
        DataFormat.Bytes);
    public static readonly RpcWireFormat MessagePackV7CK = new("msgpack7ck",
        () => new ByteArgumentListSerializer(MessagePackByteSerializer.DefaultKeyed),
        peer => new RpcByteMessageSerializerV7(peer, isCompact: true),
        DataFormat.Bytes);

    // The default format of every container unless rpc.ConfigureWireFormats(...) changes it
    public static RpcWireFormat DefaultFormat => MessagePackV7;

    // The formats every RpcWireFormatConfiguration starts with: rpc.ConfigureWireFormats(...) adds more,
    // e.g. compressed variants (AddCompressedVariants) or the formats of the serialization packages
    public static readonly ImmutableList<RpcWireFormat> All = ImmutableList.Create(
        SystemJsonV5, SystemJsonV5NP,
        SystemJsonV7, SystemJsonV7NP,
        MessagePackV5, MessagePackV5C,
        MessagePackV6, MessagePackV6C,
        MessagePackV7, MessagePackV7C, MessagePackV7CP);

    // The format keys only backends (servers, in-process peers) may use: RPC servers reject a client
    // connection that selects one. It seeds every RpcWireFormatConfiguration and resolver.
    // Newtonsoft-backed formats deserialize with TypeNameHandling.Auto and no SerializationBinder,
    // so they additionally honor nested "$type" markers - a gadget surface the other formats lack.
    // Defence in depth rather than a complete fix: polymorphic RPC arguments carry an out-of-band
    // type name that TypeRef.Resolve turns into a Type under every format.
    // To allow them in one container:
    // rpc.ConfigureWireFormats(f => f.BackendOnlyFormatKeys = f.BackendOnlyFormatKeys.Clear())
    public static ImmutableHashSet<string> BackendOnlyFormatKeys { get; }
        = ImmutableHashSet.Create(StringComparer.Ordinal,
            "njson5", "njson5np"); // ActualLab.Serialization.NewtonsoftJson formats
}
