namespace ActualLab.Rpc.Infrastructure;

/// <summary>
/// A single RPC message header: its key and a value, which is either text or bytes.
/// The value is a range in a string or a byte array, so <see cref="Slice(int, int)"/> doesn't copy it.
/// </summary>
[StructLayout(LayoutKind.Auto)]
public readonly record struct RpcHeader : ICanBeNone<RpcHeader>
{
    public static RpcHeader None => default;

    private readonly object? _source; // string, byte[], or null
    private readonly int _start;

    public RpcHeaderKey Key { get; init; }
    public string Name => Key.Name;
    public int Length { get; }

    // Tests for string: "is byte[]" is slower, because it's also true for sbyte[]
    public DataFormat Format {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _source is null or string ? DataFormat.Text : DataFormat.Bytes;
    }

    public ReadOnlySpan<char> Text {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Format == DataFormat.Text
            ? Unsafe.As<string?>(_source).AsSpan(_start, Length)
            : throw Internal.Errors.InvalidHeaderFormat(this, DataFormat.Text);
    }

    public ReadOnlySpan<byte> Bytes {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Format == DataFormat.Bytes
            ? Unsafe.As<byte[]>(_source).AsSpan(_start, Length)
            : throw Internal.Errors.InvalidHeaderFormat(this, DataFormat.Bytes);
    }

    public bool IsNone
        => Key.IsNone && _source is null;

    public RpcHeader(RpcHeaderKey key, string? value = "")
    {
        Key = key;
        _source = value;
        Length = value?.Length ?? 0;
    }

    public RpcHeader(string name, string? value = "")
        : this(RpcHeaderKey.NewOrWellKnown(name), value)
    { }

    // The array isn't copied, so it must not change afterward
    public RpcHeader(RpcHeaderKey key, byte[] value)
    {
        Key = key;
        _source = value;
        Length = value.Length;
    }

    public RpcHeader(string name, byte[] value)
        : this(RpcHeaderKey.NewOrWellKnown(name), value)
    { }

    private RpcHeader(RpcHeaderKey key, object? source, int start, int length)
    {
        Key = key;
        _source = source;
        _start = start;
        Length = length;
    }

    public override string ToString()
        => IsNone ? "(None)"
            : Format == DataFormat.Text ? $"({Name}: `{AsText()}`)"
            : $"({Name}: base64 `{AsText()}`)";

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RpcHeader With(string value)
        => new(Key, value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public RpcHeader With(byte[] value)
        => new(Key, value);

    public RpcHeader Slice(int start)
        => Slice(start, Length - start);

    public RpcHeader Slice(int start, int length)
        => (uint)start <= (uint)Length && (uint)length <= (uint)(Length - start)
            ? new(Key, _source, _start + start, length)
            : throw new ArgumentOutOfRangeException(nameof(length));

    // Bytes are converted to base64, which is also how the formats supporting only text headers send them
    public string AsText()
    {
        if (Format == DataFormat.Bytes)
            return Convert.ToBase64String(Unsafe.As<byte[]>(_source)!, _start, Length);

        var text = Unsafe.As<string?>(_source) ?? "";
        return Length == text.Length ? text : text.Substring(_start, Length);
    }

    // Reverts AsText; returns an empty array for a text that isn't a valid base64 string
    public byte[] AsBytes()
    {
        if (Format == DataFormat.Text)
            return ByteString.TryFromBase64(AsText(), out var bytes)
                ? bytes.Bytes.TryGetUnderlyingArray() ?? bytes.Bytes.ToArray()
                : ByteString.EmptyBytes;

        var source = Unsafe.As<byte[]>(_source)!;
        return Length == source.Length ? source : source.AsSpan(_start, Length).ToArray();
    }

    // Equality is based solely on the header name
    public bool Equals(RpcHeader other)
        => Key == other.Key;
    public override int GetHashCode()
        => Key.GetHashCode();
}
