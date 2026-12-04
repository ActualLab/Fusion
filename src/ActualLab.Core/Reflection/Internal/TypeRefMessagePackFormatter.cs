using MessagePack;

namespace ActualLab.Reflection.Internal;

/// <summary>
/// MessagePack formatter for <see cref="TypeRef"/>.
/// </summary>
public sealed partial class TypeRefMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, TypeRef>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, TypeRef value)
        => _stringFormatter.Serialize(ref buffer, ref state, value.AssemblyQualifiedName);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref TypeRef value)
    {
        var name = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref name);
        value = new(name!);
    }
}
