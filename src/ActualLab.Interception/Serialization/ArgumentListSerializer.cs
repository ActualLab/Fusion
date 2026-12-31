using ActualLab.Rpc;
namespace ActualLab.Interception.Serialization;

/// <summary>
/// Base class for serializers that encode and decode RPC method argument lists.
/// </summary>
public abstract class ArgumentListSerializer
{
    [ThreadStatic] private static ArrayPoolBuffer<byte>? _writeBuffer;

    public static int WriteBufferReplaceCapacity { get; set; } = 65536;
    public static int WriteBufferCapacity { get; set; } = 4096;
    public static int CopyThreshold { get; set; } = 1024;

    // Serializes arguments directly to the provided buffer
    public abstract void Serialize(ArgumentList arguments, bool needsPolymorphism, ArrayPoolBuffer<byte> buffer);
    public abstract void Deserialize(ref ArgumentList arguments, bool needsPolymorphism, ReadOnlyMemory<byte> data);

    public byte[] Serialize(ArgumentList arguments, bool needsPolymorphism)
    {
        using var buffer = new ArrayPoolBuffer<byte>(WriteBufferCapacity, false);
        Serialize(arguments, needsPolymorphism, buffer);
        return buffer.ToArray();
    }

    public ArgumentList Deserialize(ReadOnlyMemory<byte> data, ArgumentListType argumentListType, bool needsPolymorphism)
    {
        var arguments = argumentListType.Factory.Invoke();
        Deserialize(ref arguments, needsPolymorphism, data);
        return arguments;
    }

    // Takes the thread-local write buffer, so a nested call made during the serialization gets another one.
    // GetWriteBufferMemory puts it back.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ArrayPoolBuffer<byte> GetWriteBuffer()
    {
        var buffer = _writeBuffer;
        _writeBuffer = null;
        return ArrayPoolBuffer<byte>.NewOrRenew(ref buffer, WriteBufferCapacity, WriteBufferReplaceCapacity, false);
    }

    // The buffer must come from GetWriteBuffer, and it can't be used after this call
    public static ReadOnlyMemory<byte> GetWriteBufferMemory(ArrayPoolBuffer<byte> buffer)
    {
        var memory = buffer.WrittenMemory;
        if (memory.Length > CopyThreshold)
            return memory; // The result owns the buffer's array now, so the buffer can't be reused

        var result = memory.ToArray();
        if (_writeBuffer is null)
            _writeBuffer = buffer;
        else
            buffer.Dispose(); // A nested call has already put its own buffer back
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsPolymorphic(Type type)
        // An array is as polymorphic as its elements: T[] is never abstract, so without this
        // an abstract T inside it would reach the base serializer undecorated, which only
        // works for types that opt out via [RpcSerializable] - and those return false here anyway.
        => type.IsArray
            ? IsPolymorphic(type.GetElementType()!)
            : (type.IsAbstract || type == typeof(object)) && RpcSerializableAttribute.Get(type) is null;
}
