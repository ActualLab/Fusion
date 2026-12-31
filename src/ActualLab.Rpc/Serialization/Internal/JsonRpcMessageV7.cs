using System.ComponentModel;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc.Serialization.Internal;

/// <summary>
/// JSON-serializable envelope for RPC messages used by <see cref="RpcTextMessageSerializerV7"/>.
/// Its headers can be binary.
/// </summary>
[method: JsonConstructor]
public sealed record JsonRpcMessageV7(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault), DefaultValue((byte)0)]
    byte CallType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault), DefaultValue((long)0)]
    long RelatedId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault), DefaultValue(null)]
    string? Method,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    JsonRpcHeaders Headers)
{
    public JsonRpcMessageV7(RpcOutboundMessage source)
        : this(source.CallTypeId, source.RelatedId, source.MethodDef.Ref.Target!.FullName,
            source.Headers is { Length: > 0 } headers ? new JsonRpcHeaders(headers) : default)
    { }
}

/// <summary>
/// The headers of <see cref="JsonRpcMessageV7"/>. It exists because the JSON source generator of
/// .NET 8 and earlier produces invalid code for types with span properties, such as <see cref="RpcHeader"/>,
/// and only a converter of a type prevents it from processing the type's members.
/// </summary>
[JsonConverter(typeof(JsonRpcHeadersConverter))]
public readonly record struct JsonRpcHeaders(RpcHeader[]? Items);

/// <summary>
/// Source-generated JSON serializer context for <see cref="JsonRpcMessageV7"/>.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(JsonRpcMessageV7))]
internal sealed partial class JsonRpcMessageV7Context : JsonSerializerContext;
