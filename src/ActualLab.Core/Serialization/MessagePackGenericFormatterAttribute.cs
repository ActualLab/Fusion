namespace ActualLab.Serialization;

/// <summary>
/// Maps a generic type definition declared in this assembly to its MessagePack formatter definition, which is
/// generic over <c>TWriteBuffer</c>, <c>TReadBuffer</c> and the type's own type arguments, in this order.
/// <see cref="PrecompiledMessagePackFormatterFactory"/> serves it,
/// and the serialization roots make it work under NativeAOT.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class MessagePackGenericFormatterAttribute(
    Type type,
    [DynamicallyAccessedMembers(PrecompiledMessagePackFormatterFactory.FormatterMembers)] Type formatterType
    ) : Attribute
{
    public Type Type { get; } = type;
    [DynamicallyAccessedMembers(PrecompiledMessagePackFormatterFactory.FormatterMembers)]
    public Type FormatterType { get; } = formatterType;
}
