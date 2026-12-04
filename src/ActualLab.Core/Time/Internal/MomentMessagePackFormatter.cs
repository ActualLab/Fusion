using MessagePack;

namespace ActualLab.Time.Internal;

/// <summary>
/// MessagePack formatter for <see cref="Moment"/>.
/// </summary>
public sealed partial class MomentMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Moment>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    { }

    // Fixed-width int64: MessagePack v3 wrote it this way, and the bytes must stay the same
    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Moment value)
        => buffer.WriteForcedInt64(value.EpochOffsetTicks);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Moment value)
        => value = buffer.TryReadNil() ? default : new(buffer.ReadInt64());
}
