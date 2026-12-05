using System.Buffers;
using MessagePack;
using ActualLab.Caching;
using ActualLab.OS;
using ActualLab.Serialization.Internal;

namespace ActualLab.Serialization;

/// <summary>
/// An <see cref="IByteSerializer"/> implementation backed by MessagePack.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume serializable types are fully preserved")]
public class MessagePackByteSerializer : IByteSerializer
{
#if NET9_0_OR_GREATER
    private static readonly Lock StaticLock = new();
#else
    private static readonly object StaticLock = new();
#endif
    private static MessagePackSerializerOptions? _defaultOptions;
    private static MessagePackByteSerializer? _default;
    private static TypeDecoratingByteSerializer? _defaultTypeDecorating;
    private static MessagePackByteSerializer? _defaultKeyed;

    private readonly ConcurrentDictionary<Type, MessagePackByteSerializer> _typedSerializerCache
        = new(HardwareInfo.ProcessorCountPo2, 131);

    public static MessagePackFormatterResolver DefaultResolver { get; set; }
        = NewResolver(DefaultMessagePackFormatterFactory.Instance);

    public static MessagePackSerializerOptions DefaultOptions {
        get {
            if (_defaultOptions is { } value)
                return value;
            lock (StaticLock) {
                if (_defaultOptions is { } newValue)
                    return newValue;

                newValue = new(DefaultResolver);
                Volatile.Write(ref _defaultOptions, newValue);
                return newValue;
            }
        }
        set {
            lock (StaticLock)
                Volatile.Write(ref _defaultOptions, value);
        }
    }

    public static MessagePackByteSerializer Default {
        get {
            if (_default is { } value)
                return value;
            lock (StaticLock) {
                if (_default is { } newValue)
                    return newValue;

                newValue = new(DefaultOptions);
                Volatile.Write(ref _default, newValue);
                return newValue;
            }
        }
        set {
            lock (StaticLock)
                Volatile.Write(ref _default, value);
        }
    }

    public static TypeDecoratingByteSerializer DefaultTypeDecorating {
        get {
            if (_defaultTypeDecorating is { } value)
                return value;
            lock (StaticLock) {
                if (_defaultTypeDecorating is { } newValue)
                    return newValue;

                newValue = new TypeDecoratingByteSerializer(Default);
                Volatile.Write(ref _defaultTypeDecorating, newValue);
                return newValue;
            }
        }
        set {
            lock (StaticLock)
                Volatile.Write(ref _defaultTypeDecorating, value);
        }
    }

    // Keyed MessagePack: string-keyed maps instead of [Key(N)] arrays for the types of your app
    // (see KeyedMessagePackFormatterFactory). It relies on dynamic code, so it doesn't work under NativeAOT.
    public static MessagePackByteSerializer DefaultKeyed {
        get {
            if (_defaultKeyed is { } value)
                return value;
            lock (StaticLock) {
                if (_defaultKeyed is { } newValue)
                    return newValue;

                newValue = new(DefaultOptions with {
                    Resolver = NewResolver(KeyedMessagePackFormatterFactory.Instance),
                });
                Volatile.Write(ref _defaultKeyed, newValue);
                return newValue;
            }
        }
        set {
            lock (StaticLock)
                Volatile.Write(ref _defaultKeyed, value);
        }
    }

    // Nil in a non-nullable member and a missing required member are accepted, as MessagePack v3 did:
    // the payloads of older peers and stored data may have them
    public static MessagePackFormatterResolver NewResolver(MessagePackFormatterFactory factory)
        => new(factory) {
            ValidateNullableAnnotations = false,
            ValidateRequiredMembers = false,
        };

    // Instance members

    public MessagePackSerializerOptions Options { get; }
    // The serializer typed serializers expose as ByteSerializer.Current:
    // their untyped (root) serializer, since only it can (de)serialize any type
    public IByteSerializer Root { get; protected set; }

    public MessagePackByteSerializer() : this(DefaultOptions) { }

    public MessagePackByteSerializer(MessagePackSerializerOptions options)
    {
        // Values are read one at a time via MessagePackReader, which rejects a MessageProcessor,
        // so writing through one would produce bytes this serializer can't read back
        if (options.MessageProcessor is not null)
            throw new ArgumentException(
                "MessagePack options with a MessageProcessor (e.g. MessagePack's LZ4 compression) aren't supported: "
                + "compress at the transport level instead, e.g. with RPC's compressed wire formats.",
                nameof(options));

        Options = options;
        Root = this;
    }

    public IByteSerializer<T> ToTyped<T>(Type? serializedType = null)
        => (IByteSerializer<T>)GetTypedSerializer(serializedType ?? typeof(T));

    // Unscoped API

    public virtual object? ReadUnscoped(ReadOnlyMemory<byte> data, Type type, out int readLength)
        => GetTypedSerializer(type).ReadUnscoped(data, type, out readLength);

    public virtual void WriteUnscoped(IBufferWriter<byte> bufferWriter, object? value, Type type)
        => GetTypedSerializer(type).WriteUnscoped(bufferWriter, value, type);

    // Private methods

    private MessagePackByteSerializer GetTypedSerializer(Type serializedType)
        => _typedSerializerCache.GetOrAdd(serializedType,
            static (type1, self) => GenericInstanceCache
                .GetUnsafe<Func<MessagePackSerializerOptions, Type, IByteSerializer, MessagePackByteSerializer>>(
                    typeof(TypedFactory<>), type1)
                .Invoke(self.Options, type1, self.Root),
            this);

    // Nested types

    /// <summary>
    /// Factory that creates <see cref="MessagePackByteSerializer{T}"/> constructor delegates.
    /// </summary>
    public sealed class TypedFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<MessagePackSerializerOptions, Type, IByteSerializer, MessagePackByteSerializer>)(
                static (options, type, root) => new MessagePackByteSerializer<T>(options, type, root));
    }
}

/// <summary>
/// A typed <see cref="MessagePackByteSerializer"/> that serializes values of type <typeparamref name="T"/>.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume serializable types are fully preserved")]
public class MessagePackByteSerializer<T> : MessagePackByteSerializer, IByteSerializer<T>
{
    public Type SerializedType { get; }

    public MessagePackByteSerializer(
        MessagePackSerializerOptions options,
        Type serializedType,
        IByteSerializer? root = null)
        : base(options)
    {
        SerializedType = serializedType;
        if (root is not null)
            Root = root;
    }

    // Unscoped API

    public override object? ReadUnscoped(ReadOnlyMemory<byte> data, Type type, out int readLength)
        // ReSharper disable once HeapView.PossibleBoxingAllocation
        => type == SerializedType
            ? ReadUnscoped(data, out readLength)
            : base.ReadUnscoped(data, type, out readLength);

    public override void WriteUnscoped(IBufferWriter<byte> bufferWriter, object? value, Type type)
    {
        if (type == SerializedType)
            WriteUnscoped(bufferWriter, (T)value!);
        else
            base.WriteUnscoped(bufferWriter, value, type);
    }

    public T ReadUnscoped(ReadOnlyMemory<byte> data, out int readLength)
    {
#if NET9_0_OR_GREATER
        var reader = new MessagePackReader(data.Span);
#else
        var reader = new MessagePackReader(data);
#endif
        try {
            var result = reader.Deserialize<T>(Options);
            readLength = (int)reader.BytesConsumed;
            return result;
        }
        finally {
            reader.Dispose();
        }
    }

    public void WriteUnscoped(IBufferWriter<byte> bufferWriter, T value)
        => MessagePackSerializer.Serialize(bufferWriter, value, Options);
}
