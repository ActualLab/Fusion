using MessagePack;

namespace ActualLab.Time.Internal;

/// <summary>
/// MessagePack formatter for <see cref="CpuTimestamp"/>.
/// </summary>
public sealed partial class CpuTimestampMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, CpuTimestamp>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    { }

    // Fixed-width int64: MessagePack v3 wrote it this way, and the bytes must stay the same
    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, CpuTimestamp value)
        => buffer.WriteForcedInt64(value.Value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref CpuTimestamp value)
        => value = buffer.TryReadNil() ? default : new(buffer.ReadInt64());
}
