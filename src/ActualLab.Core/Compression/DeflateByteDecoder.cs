using System.Buffers;
using System.IO.Compression;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Compression;

/// <summary>
/// The decoding counterpart of <see cref="DeflateByteEncoder"/>.
/// </summary>
public sealed class DeflateByteDecoder : ByteDecoder
{
    private const int OutputSpanSizeHint = 16 * 1024;

    private readonly MemoryStream _input = new();
    private readonly byte[] _probeBuffer = new byte[1];
    private DeflateStream _deflateStream;

    public DeflateByteCodec Codec { get; }

    public DeflateByteDecoder(DeflateByteCodec? codec = null)
    {
        Codec = codec ??= DeflateByteCodec.Default;
        codec.Validate();
        _deflateStream = NewDeflateStream();
    }

    public override void Dispose()
        => _deflateStream.Dispose();

    public override void Decode(ReadOnlyMemory<byte> source, IBufferWriter<byte> target, int maxLength)
    {
        if (source.IsEmpty)
            return;

        var (length, offset) = ReadLength(source.Span);
        if (length > (uint)Math.Max(0, maxLength))
            throw Errors.SizeLimitExceeded("Decompressed frame");

        SetInput(source.Span[offset..]);
        try {
            var remaining = (int)length;
            while (remaining > 0) {
                var memory = target.GetMemory(Math.Min(remaining, OutputSpanSizeHint));
                if (memory.Length > remaining)
                    memory = memory[..remaining];
                var readLength = Read(memory);
                if (readLength == 0)
                    throw Errors.DeflateDecodeFailed();

                target.Advance(readLength);
                remaining -= readLength;
            }
            // Makes the inflater consume the rest of this frame, which can't contain any more data
            if (_deflateStream.Read(_probeBuffer, 0, 1) != 0 || _input.Position != _input.Length)
                throw Errors.DeflateDecodeFailed();
        }
        catch (Exception e) when (e is InvalidDataException or IOException) {
            throw Errors.DeflateDecodeFailed();
        }
    }

    public override void Reset()
    {
        _deflateStream.Dispose();
        _deflateStream = NewDeflateStream();
    }

    // Private methods

    private DeflateStream NewDeflateStream()
        => new(_input, CompressionMode.Decompress, leaveOpen: true);

    private static (uint Length, int Offset) ReadLength(ReadOnlySpan<byte> source)
    {
        var length = 0ul;
        for (var i = 0; i < Math.Min(source.Length, 5); i++) {
            var b = source[i];
            length |= (ulong)(b & 0x7F) << (7 * i);
            if (b < 0x80)
                return length is > 0 and <= int.MaxValue
                    ? ((uint)length, i + 1)
                    : throw Errors.DeflateDecodeFailed();
        }
        throw Errors.DeflateDecodeFailed();
    }

    private void SetInput(ReadOnlySpan<byte> source)
    {
        _input.SetLength(0);
        if (_input.Capacity > DeflateByteEncoder.MaxRetainedBufferSize)
            _input.Capacity = DeflateByteEncoder.MaxRetainedBufferSize;
        var tail = DeflateByteEncoder.BlockTail;
        _input.SetLength(source.Length + tail.Length);
        var buffer = _input.GetBuffer().AsSpan(0, (int)_input.Length);
        source.CopyTo(buffer);
        tail.CopyTo(buffer[source.Length..]);
        _input.Position = 0;
    }

    private int Read(Memory<byte> memory)
    {
#if NETSTANDARD2_0
        var buffer = new byte[memory.Length];
        var readLength = _deflateStream.Read(buffer, 0, buffer.Length);
        buffer.AsSpan(0, readLength).CopyTo(memory.Span);
        return readLength;
#else
        return _deflateStream.Read(memory.Span);
#endif
    }
}
