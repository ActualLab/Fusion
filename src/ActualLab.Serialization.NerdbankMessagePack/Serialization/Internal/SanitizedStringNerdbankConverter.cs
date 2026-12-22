using ActualLab.Compliance;
using Nerdbank.MessagePack;

namespace ActualLab.Serialization.Internal;

/// <summary>
/// Nerdbank.MessagePack converter for <see cref="SanitizedString{TSanitizer}"/> - writes the value
/// as a <see cref="string"/>, masked while <see cref="Sanitization"/> is active.
/// </summary>
public sealed class SanitizedStringNerdbankConverter<TSanitizer> : MessagePackConverter<SanitizedString<TSanitizer>>
    where TSanitizer : Sanitizer
{
    public override SanitizedString<TSanitizer> Read(ref MessagePackReader reader, SerializationContext context)
        => new(reader.ReadString());

    public override void Write(
        ref MessagePackWriter writer, in SanitizedString<TSanitizer> value, SerializationContext context)
        => writer.Write(value.ToString());
}
