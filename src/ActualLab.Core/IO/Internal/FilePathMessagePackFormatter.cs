using MessagePack;

namespace ActualLab.IO.Internal;

/// <summary>
/// MessagePack formatter for <see cref="FilePath"/>.
/// </summary>
public sealed partial class FilePathMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, FilePath>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, string?> _stringFormatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _stringFormatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, string?>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, FilePath value)
        => _stringFormatter.Serialize(ref buffer, ref state, value.Value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref FilePath value)
    {
        var path = default(string);
        _stringFormatter.Deserialize(ref buffer, ref state, ref path);
        value = new(path!);
    }
}
