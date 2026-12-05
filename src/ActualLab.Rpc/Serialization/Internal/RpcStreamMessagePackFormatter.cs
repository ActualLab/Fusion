using ActualLab.Rpc.Infrastructure;
using MessagePack;

namespace ActualLab.Rpc.Serialization.Internal;

// Member names are this formatter's own wire form, so they bypass the resolver's string formatter
#pragma warning disable MsgPack104

/// <summary>
/// The MessagePack formatter of <see cref="RpcStream{T}"/>: a map keyed by member names, byte for byte what
/// MessagePack's source generator produced when <see cref="RpcStream{T}"/> was a [MessagePackObject(true)].
/// </summary>
public sealed partial class RpcStreamMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, RpcStream<T>?>
{
    private const int AckPeriodMember = 1;
    private const int AckAdvanceMember = 2;
    private const int SerializedIdMember = 4;
    private const int AllowReconnectMember = 8;
    private const int IsRealTimeMember = 16;

    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, RpcObjectId> _idFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _idFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, RpcObjectId>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, RpcStream<T>? value)
    {
        if (value is null) {
            buffer.WriteNil();
            return;
        }

        state.Enter();
        buffer.WriteMapHeader(5);
        buffer.WriteString("AckPeriod"u8);
        buffer.WriteInt32(value.AckPeriod);
        buffer.WriteString("AckAdvance"u8);
        buffer.WriteInt32(value.AckAdvance);
        buffer.WriteString("SerializedId"u8);
        _idFormatter.Serialize(ref buffer, ref state, value.SerializedId);
        buffer.WriteString("AllowReconnect"u8);
        buffer.WriteBoolean(value.AllowReconnect);
        buffer.WriteString("IsRealTime"u8);
        buffer.WriteBoolean(value.IsRealTime);
        state.Exit();
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref RpcStream<T>? value)
    {
        if (buffer.TryReadNil()) {
            value = null;
            return;
        }

        // Like the generated formatter: an absent member is read as its type's default
        int ackPeriod = 0, ackAdvance = 0;
        bool allowReconnect = false, isRealTime = false;
        var serializedId = default(RpcObjectId);
        var seenMembers = 0;
        state.Enter();
        var count = buffer.ReadMapHeader(ref state);
        for (var i = 0; i < count; i++) {
            var member = ReadMember(ref buffer);
            if (member == 0) {
                buffer.Skip();
                continue;
            }
            if ((seenMembers & member) != 0)
                throw new MessagePackSerializationException($"Duplicate key in {typeof(RpcStream<T>).GetName()}.");

            seenMembers |= member;
            switch (member) {
            case AckPeriodMember:
                ackPeriod = buffer.ReadInt32();
                break;
            case AckAdvanceMember:
                ackAdvance = buffer.ReadInt32();
                break;
            case SerializedIdMember:
                _idFormatter.Deserialize(ref buffer, ref state, ref serializedId);
                break;
            case AllowReconnectMember:
                allowReconnect = buffer.ReadBoolean();
                break;
            default:
                isRealTime = buffer.ReadBoolean();
                break;
            }
        }
        state.Exit();
        var stream = new RpcStream<T>() {
            AckPeriod = ackPeriod,
            AckAdvance = ackAdvance,
            AllowReconnect = allowReconnect,
            IsRealTime = isRealTime,
        };
        if ((seenMembers & SerializedIdMember) != 0)
            stream.SerializedId = serializedId;
        value = stream;
    }

    // Private methods

    // Returns the member's bit, or 0 for an unknown key
    private static int ReadMember(ref TReadBuffer buffer)
    {
        var byteCount = buffer.ReadStringHeader();
        if (!buffer.TryGetSpan(byteCount, out var key))
            throw new MessagePackSerializationException(
                $"Unexpected end of a map key in {typeof(RpcStream<T>).GetName()}.");

        key = key[..byteCount];
        var member = key.SequenceEqual("AckPeriod"u8) ? AckPeriodMember
            : key.SequenceEqual("AckAdvance"u8) ? AckAdvanceMember
            : key.SequenceEqual("SerializedId"u8) ? SerializedIdMember
            : key.SequenceEqual("AllowReconnect"u8) ? AllowReconnectMember
            : key.SequenceEqual("IsRealTime"u8) ? IsRealTimeMember
            : 0;
        buffer.Advance(byteCount);
        return member;
    }
}
