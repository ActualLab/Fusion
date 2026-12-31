using ActualLab.Internal;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization.Internal;

namespace ActualLab.Rpc.Serialization;

/// <summary>
/// V7 JSON-based text message serializer: the same as <see cref="RpcTextMessageSerializerV3"/>,
/// but its headers can be binary.
/// </summary>
public sealed class RpcTextMessageSerializerV7(RpcPeer peer) : RpcTextMessageSerializerV3(peer)
{
    // Text headers are the largest ones: they're in [], and JSON escaping expands them more than Base64 does
    private const int MaxTextHeaderSyntaxSize = 2;

    public new const int MaxEnvelopeSize = RpcTextMessageSerializerV3.MaxEnvelopeSize
        + MaxHeaderCount * MaxTextHeaderSyntaxSize; // 244,359

    public override bool SupportsBinaryHeaders => true;
    protected override int EnvelopeSizeLimit => MaxEnvelopeSize;

    public static new int GetMaxMessageSize(int maxArgumentDataSize)
        => checked(MaxEnvelopeSize + 1 + maxArgumentDataSize);

    // Protected methods

    protected override (byte CallTypeId, long RelatedId, string Method, RpcHeader[]? Headers) ReadEnvelope(
        ref Utf8JsonReader reader)
    {
        var m = (JsonRpcMessageV7)JsonSerializer
            .Deserialize(ref reader, typeof(JsonRpcMessageV7), JsonRpcMessageV7Context.Default)!;
        if (IsUtf8SizeExceeded(m.Method ?? "", MaxMethodRefSize))
            throw Errors.SizeLimitExceeded();

        foreach (var header in m.Headers.Items.OrEmpty())
            ValidateHeader(header);
        return (m.CallType, m.RelatedId, m.Method ?? "", m.Headers.Items);
    }

    protected override void WriteEnvelope(Utf8JsonWriter writer, RpcOutboundMessage message)
        => JsonSerializer.Serialize(
            writer, new JsonRpcMessageV7(message), typeof(JsonRpcMessageV7), JsonRpcMessageV7Context.Default);
}
