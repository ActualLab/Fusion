using System.Buffers;
using System.Text;
using Cysharp.Text;

namespace ActualLab.Text;

/// <summary>
/// Extension methods for <see cref="System.Text.Decoder"/>.
/// </summary>
#if NETSTANDARD2_0
public static unsafe class DecoderExt
#else
public static class DecoderExt
#endif
{
    // A single character may need two UTF-16 chars, and Convert throws if the target can't fit it
    private const int MinTargetLength = 4;

    public static string Convert(this Decoder decoder, ReadOnlySpan<byte> source)
    {
        var sb = ZString.CreateStringBuilder(); // Fine here: it is used zero-alloc IBufferWriter<char>
        try {
            decoder.Convert(source, ref sb);
            return sb.ToString();
        }
        finally {
            sb.Dispose();
        }
    }

    public static void Convert(this Decoder decoder, ReadOnlySpan<byte> source, IBufferWriter<char> target, bool flush = true)
    {
        while (true) {
            int charsUsed, bytesUsed;
            bool completed;
            var freeSpan = target.GetSpan(Math.Max(source.Length, MinTargetLength));
#if NETSTANDARD2_0
            // An empty span pins as a null pointer, which .NET Framework rejects,
            // and returning early instead would skip the flush of the decoder's state.
            byte emptySource = default;
            fixed (byte* sourcePtr = &source.GetPinnableReference())
            fixed (char* freeSpanPtr = &freeSpan.GetPinnableReference())
                decoder.Convert(sourcePtr is null ? &emptySource : sourcePtr, source.Length,
                    freeSpanPtr, freeSpan.Length,
                    flush, out bytesUsed, out charsUsed, out completed);
#else
            decoder.Convert(source, freeSpan, flush, out bytesUsed, out charsUsed, out completed);
#endif
            target.Advance(charsUsed);
            if (completed)
                return;

            source = source[bytesUsed..];
        }
    }

    public static void Convert(this Decoder decoder, ReadOnlySpan<byte> source, ref Utf16ValueStringBuilder target, bool flush = true)
    {
        while (true) {
            int charsUsed, bytesUsed;
            bool completed;
            var freeSpan = target.GetSpan(Math.Max(source.Length, MinTargetLength));
#if NETSTANDARD2_0
            // An empty span pins as a null pointer, which .NET Framework rejects,
            // and returning early instead would skip the flush of the decoder's state.
            byte emptySource = default;
            fixed (byte* sourcePtr = &source.GetPinnableReference())
            fixed (char* freeSpanPtr = &freeSpan.GetPinnableReference())
                decoder.Convert(sourcePtr is null ? &emptySource : sourcePtr, source.Length,
                    freeSpanPtr, freeSpan.Length,
                    flush, out bytesUsed, out charsUsed, out completed);
#else
            decoder.Convert(source, freeSpan, flush, out bytesUsed, out charsUsed, out completed);
#endif
            target.Advance(charsUsed);
            if (completed)
                return;

            source = source[bytesUsed..];
        }
    }
}
