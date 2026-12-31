using ActualLab.Interception.Internal;
using ActualLab.IO.Internal;

namespace ActualLab.Interception.Serialization;

/// <summary>
/// A "no polymorphism" variant of <see cref="TextArgumentListSerializer"/>
/// that throws when polymorphic serialization is requested.
/// </summary>
// ReSharper disable once InconsistentNaming
public sealed class TextArgumentListSerializerNP(ITextSerializer baseSerializer) : ArgumentListSerializer
{
    private static readonly byte Delimiter = 0x1F;

    [ThreadStatic] private static Utf8TextWriter? _utf8Buffer;
    public static int Utf8BufferReplaceCapacity { get; set; } = 65536 * 2;

    private ITextSerializer BaseSerializer { get; } = baseSerializer;
    private ITextSerializer BaseSerializerRoot { get; } = baseSerializer.Root;

    public override void Serialize(ArgumentList arguments, bool needsPolymorphism, ArrayPoolBuffer<byte> buffer)
    {
        // Items are serialized with Read/WriteUnscoped in a single scope per argument list
        using var _ = new ByteSerializer.Scope(BaseSerializerRoot);
        // The writer is taken, so a nested call made by an item's serializer gets another one
        var writer = _utf8Buffer ?? new Utf8TextWriter();
        _utf8Buffer = null;
        try {
            var itemTypes = arguments.Type.ItemTypes;
            for (var i = 0; i < itemTypes.Length; i++) {
                var type = itemTypes[i];
                if (type == typeof(CancellationToken))
                    continue;

                var item = arguments.GetUntyped(i);
                if (needsPolymorphism && IsPolymorphic(type) && item is not null) {
                    var itemType = item.GetType();
                    if (itemType != type)
                        throw Errors.PolymorphicObjectButNonPolymorphicSerializer(type, itemType);
                }
                BaseSerializer.WriteUnscoped(writer, item, type);
                writer.WriteLiteral(Delimiter);
            }

            var span = writer.Buffer.AsSpan();
            if (span.Length >= 1 && span[^1] == Delimiter)
                span = span[..^1];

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
        // Deserialization never encounters polymorphic data because Serialize already rejects it.
        // We just deserialize as the declared type.
        var itemTypes = arguments.Type.ItemTypes;
        for (var i = 0; i < itemTypes.Length; i++) {
            var type = itemTypes[i];
            if (type == typeof(CancellationToken)) {
                arguments.SetCancellationToken(i, default);
                continue;
            }

            arguments.SetUntyped(i, BaseSerializer.ReadDelimitedUnscoped(ref data, type, Delimiter));
        }
    }
}
