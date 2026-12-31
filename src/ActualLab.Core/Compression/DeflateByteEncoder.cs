using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Compression;

/// <summary>
/// A <see cref="ByteEncoder"/> backed by <see cref="DeflateStream"/>. Every frame is a varint length of
/// its data followed by raw deflate blocks. The last block is always an empty stored one,
/// and its constant tail (see <see cref="BlockTail"/>) is omitted.
/// </summary>
public sealed class DeflateByteEncoder : ByteEncoder
{
    internal const int MaxRetainedBufferSize = 64 * 1024;
    private const int MaxLengthPrefixSize = 5;
    private const int StoredBlockHeaderSize = 5;
    private const int MaxStoredBlockSize = ushort.MaxValue;

    internal static ReadOnlySpan<byte> BlockTail => [0, 0, 0xFF, 0xFF];

    private readonly MemoryStream _output = new();
    private DeflateStream _deflateStream;

    public DeflateByteCodec Codec { get; }

    public DeflateByteEncoder(DeflateByteCodec? codec = null)
    {
        Codec = codec ??= DeflateByteCodec.Default;
        codec.Validate();
        _deflateStream = NewDeflateStream();
    }

    public override void Dispose()
        => _deflateStream.Dispose();

    public override void Encode(ReadOnlySpan<byte> source, IBufferWriter<byte> target)
    {
        if (source.IsEmpty)
            return;

        _output.SetLength(0);
#if NETSTANDARD2_0
        var sourceArray = source.ToArray();
        _deflateStream.Write(sourceArray, 0, sourceArray.Length);
#else
        _deflateStream.Write(source);
#endif
        _deflateStream.Flush();
        var encoded = _output.GetBuffer().AsSpan(0, (int)_output.Length);
        if (!encoded.EndsWith(BlockTail))
            throw Errors.DeflateEncodeFailed();

        encoded = encoded[..^BlockTail.Length];
        var span = target.GetSpan(GetMaxEncodedLength(source.Length));
        var length = span.WriteVarUInt32((uint)source.Length);
        if (encoded.Length <= GetStoredLength(source.Length)) {
            encoded.CopyTo(span[length..]);
            length += encoded.Length;
        }
        else
            length += WriteStored(source, span[length..]);
        target.Advance(length);
        if (_output.Capacity > MaxRetainedBufferSize) {
            _output.SetLength(0);
            _output.Capacity = MaxRetainedBufferSize;
        }
    }

    public override int GetMaxEncodedLength(int sourceLength)
    {
        if (sourceLength <= 0)
            return 0;

        var maxLength = MaxLengthPrefixSize + GetStoredLength(sourceLength);
        return maxLength >= int.MaxValue ? int.MaxValue : (int)maxLength;
    }

    public override void Reset()
    {
        _deflateStream.Dispose();
        _deflateStream = NewDeflateStream();
    }

    // Private methods

    private DeflateStream NewDeflateStream()
        => new(_output, Codec.Level, leaveOpen: true);

    private static long GetStoredLength(int sourceLength)
    {
        var blockCount = (sourceLength + (long)MaxStoredBlockSize - 1) / MaxStoredBlockSize;
        return sourceLength + blockCount * StoredBlockHeaderSize + 1;
    }

    // Replaces the output of DeflateStream when it's larger than its input: the fastest levels may add 12%.
    // The next frames may still refer to this one, since the decoder's window contains just the decoded data.
    private static int WriteStored(ReadOnlySpan<byte> source, Span<byte> target)
    {
        var length = 0;
        while (!source.IsEmpty) {
            var block = source[..Math.Min(source.Length, MaxStoredBlockSize)];
            target[length] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(target[(length + 1)..], (ushort)block.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(target[(length + 3)..], (ushort)~block.Length);
            length += StoredBlockHeaderSize;
            block.CopyTo(target[length..]);
            length += block.Length;
            source = source[block.Length..];
        }
        target[length++] = 0; // The header of the last block, i.e. the one with the omitted tail
        return length;
    }
}
