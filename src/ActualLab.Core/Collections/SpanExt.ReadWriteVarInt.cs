namespace ActualLab.Collections;

public static partial class SpanExt
{
    // Signed varints are zigzag-encoded, so the encoded size depends on the magnitude rather than the sign:
    // -64..63 takes 1 byte

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int WriteVarInt32(this Span<byte> span, int source, int offset = 0)
        => span.WriteVarUInt32((uint)((source << 1) ^ (source >> 31)), offset);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int WriteVarInt64(this Span<byte> span, long source, int offset = 0)
        => span.WriteVarUInt64((ulong)((source << 1) ^ (source >> 63)), offset);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (int Value, int Offset) ReadVarInt32(this ReadOnlySpan<byte> span, int offset = 0)
    {
        var (value, endOffset) = span.ReadVarUInt32(offset);
        return ((int)(value >> 1) ^ -(int)(value & 1), endOffset);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (long Value, int Offset) ReadVarInt64(this ReadOnlySpan<byte> span, int offset = 0)
    {
        var (value, endOffset) = span.ReadVarUInt64(offset);
        return ((long)(value >> 1) ^ -(long)(value & 1), endOffset);
    }
}
