using MessagePack;

namespace ActualLab.Rpc.Caching;

/// <summary>
/// Represents a cached RPC response value containing serialized data and an optional content hash.
/// </summary>
/// <remarks>
/// Wire-format note: any change to the [Key(N)]/[MessagePackOrder] layout below MUST be mirrored
/// in <c>RpcCacheValueNerdbankConverter</c> (ActualLab.Serialization.NerdbankMessagePack) so the
/// Nerdbank wire stays byte-compatible with MessagePack-CSharp and the TS RPC client.
/// </remarks>
[StructLayout(LayoutKind.Auto)]
[DataContract, MessagePackObject]
public sealed partial record RpcCacheValue(
    [property: DataMember(Order = 0), Key(0)] ReadOnlyMemory<byte> Data,
    [property: DataMember(Order = 1), Key(1)] byte[] Hash)
{
    public static readonly RpcCacheValue RequestHash = new(default, []);

    [JsonIgnore, IgnoreDataMember, IgnoreMember]
    public bool HasHash {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Hash is { Length: > 0 };
    }

    public override string ToString()
        => ToString(64);

    public string ToString(int maxDataLength)
    {
        var data = new ByteString(Data).ToString(maxDataLength);
        return HasHash
            ? string.Concat(data, "-Hash=", Convert.ToBase64String(Hash))
            : data;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HashOrDataEquals(RpcCacheValue other)
        => HashEquals(other) || DataEquals(other);

    public bool HashEquals(RpcCacheValue other)
        => HasHash && Hash.AsSpan().SequenceEqual(other.Hash);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool DataEquals(RpcCacheValue other)
        => Data.Span.SequenceEqual(other.Data.Span);

    // Equality

    public bool Equals(RpcCacheValue? other)
        => other is not null
            && Hash.AsSpan().SequenceEqual(other.Hash)
            && Data.Span.SequenceEqual(other.Data.Span);

    public override int GetHashCode()
        => new ByteString(Hash).GetHashCode() ^ Data.Span.GetPartialXxHash3();
}
