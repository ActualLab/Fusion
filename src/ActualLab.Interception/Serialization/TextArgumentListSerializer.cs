using ActualLab.Interception.Internal;
using ActualLab.Interception.Serialization.Internal;
using ActualLab.IO.Internal;

namespace ActualLab.Interception.Serialization;

/// <summary>
/// V4 text-based <see cref="ArgumentListSerializer"/> that uses a unit-separator delimiter between arguments.
/// </summary>
public sealed class TextArgumentListSerializer(ITextSerializer baseSerializer) : ArgumentListSerializer
{
    // We use US (Unit separator, 0x1F) character here.
    // RS (Record separator, 0x1E) is used by WebSocketChannel to compose N-message frames.
    private static readonly byte Delimiter = 0x1F;

    [ThreadStatic] private static Utf8TextWriter? _utf8Buffer;
    public static int Utf8BufferReplaceCapacity { get; set; } = 65536 * 2; // The base capacity is 65536

    private ITextSerializer BaseSerializer { get; } = baseSerializer;
    private ITextSerializer BaseSerializerRoot { get; } = baseSerializer.Root;

    public override void Serialize(ArgumentList arguments, bool needsPolymorphism, ArrayPoolBuffer<byte> buffer)
    {
        // Items are serialized with Read/WriteUnscoped in a single scope per argument list
        // The writer is taken, so a nested call made by an item's serializer gets another one
        var writer = _utf8Buffer ?? new Utf8TextWriter();
        _utf8Buffer = null;
        using var _ = new ByteSerializer.Scope(BaseSerializerRoot);
        try {
            var itemTypes = arguments.Type.ItemTypes;
            for (var i = 0; i < itemTypes.Length; i++) {
                var type = itemTypes[i];
                if (type == typeof(CancellationToken))
                    continue;

                var item = arguments.GetUntyped(i);
                if (needsPolymorphism && IsPolymorphic(type)) {
                    if (item is null)
                        TextTypeSerializer.WriteDerivedItemType(writer, type, typeof(NullValue));
                    else {
                        var itemType = item.GetType();
                        TextTypeSerializer.WriteDerivedItemType(writer, type, itemType);
                        BaseSerializer.WriteUnscoped(writer, item, itemType);
                    }
                }
                else
                    BaseSerializer.WriteUnscoped(writer, item, type);
                writer.WriteLiteral(Delimiter);
            }

            var span = writer.Buffer.AsSpan();
            if (span.Length >= 1 && span[^1] == Delimiter)
                span = span[..^1];

            // Copy to provided buffer
            var dest = buffer.GetSpan(span.Length);
            span.CopyTo(dest);
            buffer.Advance(span.Length);
        }
        finally {
            if (_utf8Buffer is null) {
                writer.Renew(Utf8BufferReplaceCapacity);
                _utf8Buffer = writer;
            }
            else
                writer.Dispose(); // A nested call has already put its own writer back
        }
    }

    public override void Deserialize(ref ArgumentList arguments, bool needsPolymorphism, ReadOnlyMemory<byte> data)
    {
        using var _ = new ByteSerializer.Scope(BaseSerializerRoot);
        var itemTypes = arguments.Type.ItemTypes;
        for (var i = 0; i < itemTypes.Length; i++) {
            var type = itemTypes[i];
            if (type == typeof(CancellationToken)) {
                arguments.SetCancellationToken(i, default);
                continue;
            }

            object? item;
            if (needsPolymorphism && IsPolymorphic(type)) {
                var itemType = TextTypeSerializer.ReadDerivedItemType(ref data, type);
                if (itemType != typeof(NullValue))
                    item = BaseSerializer.ReadDelimitedUnscoped(ref data, itemType, Delimiter);
                else {
                    item = null;
                    SkipDelimiter(ref data);
                }
            }
            else
                item = BaseSerializer.ReadDelimitedUnscoped(ref data, type, Delimiter);
            arguments.SetUntyped(i, item);
        }
    }

    // Private methods

    private static void SkipDelimiter(ref ReadOnlyMemory<byte> data)
    {
        if (data.IsEmpty)
            return; // The last item has no delimiter
        if (data.Span[0] != Delimiter)
            throw Errors.InvalidItemTypeFormat();

        data = data[1..];
    }
}
