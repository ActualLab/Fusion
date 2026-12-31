using System.Buffers.Binary;

namespace ActualLab.IO.Internal;

/// <summary>
/// A ref struct that sequentially writes binary primitives and length-prefixed spans
/// into a <see cref="Span{T}"/> of bytes.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public ref struct SpanWriter(Span<byte> buffer)
{
    public Span<byte> Span = buffer;
    public Span<byte> Remaining = buffer;

    public int Position {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Span.Length - Remaining.Length;
    }

    public override string ToString()
        => $"{nameof(SpanWriter)} @ {Position} / {Span.Length}";

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Advance(int count)
        => Remaining = Remaining.Slice(count);

    public void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Remaining, value);
        Advance(4);
    }

    public void WriteNativeUInt32(uint value)
    {
        var target = Remaining;
        Advance(4); // Goes first: it's what checks the length
        target.WriteUnchecked(value);
    }

    public void WriteUInt64(ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(Remaining, value);
        Advance(8);
    }

    public void WriteNativeUInt64(ulong value)
    {
        var target = Remaining;
        Advance(8); // Goes first: it's what checks the length
        target.WriteUnchecked(value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteVarUInt32(uint value, int offset = 0)
        => Advance(Remaining.WriteVarUInt32(value, offset));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteVarUInt64(ulong value, int offset = 0)
        => Advance(Remaining.WriteVarUInt64(value, offset));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteVarInt32(int value, int offset = 0)
        => Advance(Remaining.WriteVarInt32(value, offset));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteVarInt64(long value, int offset = 0)
        => Advance(Remaining.WriteVarInt64(value, offset));

    public void WriteL1Span(ReadOnlySpan<byte> span)
    {
        if (span.Length > 0xFF)
            throw new ArgumentOutOfRangeException(nameof(span), "Source length exceeds 255 bytes.");

        Remaining[0] = (byte)span.Length;
        span.CopyTo(Remaining[1..]);
        Advance(1 + span.Length);
    }

    public void WriteL2Span(ReadOnlySpan<byte> span)
    {
        if (span.Length > 0xFFFF)
            throw new ArgumentOutOfRangeException(nameof(span), "Source length exceeds 65535 bytes.");

        BinaryPrimitives.WriteUInt16LittleEndian(Remaining, (ushort)span.Length);
        span.CopyTo(Remaining[2..]);
        Advance(2 + span.Length);
    }

    public void WriteNativeL2Span(ReadOnlySpan<byte> span)
    {
        if (span.Length > 0xFFFF)
            throw new ArgumentOutOfRangeException(nameof(span), "Source length exceeds 65535 bytes.");

        var target = Remaining;
        Advance(2 + span.Length); // Goes first: it's what checks the length
        target.WriteUnchecked((ushort)span.Length);
        span.CopyTo(target[2..]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteL4Span(ReadOnlySpan<byte> span)
    {
        BinaryPrimitives.WriteInt32LittleEndian(Remaining, span.Length);
        Advance(4);
        span.CopyTo(Remaining);
        Advance(span.Length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteNativeL4Span(ReadOnlySpan<byte> span)
    {
        var target = Remaining;
        Advance(4); // Goes first: it's what checks the length
        target.WriteUnchecked(span.Length);
        span.CopyTo(Remaining);
        Advance(span.Length);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteLVarSpan(ReadOnlySpan<byte> span)
    {
        WriteVarUInt32((uint)span.Length);
        span.CopyTo(Remaining);
        Advance(span.Length);
    }
}
