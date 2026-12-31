namespace ActualLab.Internal;

/// <summary>
/// Factory methods for creating common framework exceptions.
/// </summary>
public static class Errors
{
    public static Exception ConstructorNotFound(Type type, Type[] argumentTypes)
        => new MissingMethodException(
            $"'{type}' has no public constructor matching ({argumentTypes.ToDelimitedString()}). "
            + "If the app is trimmed, make sure the constructor is preserved.");

    public static Exception ConstructorNotRooted(Type type, Exception innerException)
        => new MissingMethodException(
            $"Type '{type}' has no public parameterless constructor at runtime. "
            + "If the app is trimmed, keep it by adding "
            + $"'static {type.Name}() => CodeKeeper.Keep<{type.Name}>();' to the type.",
            innerException);

    public static Exception MustBeClass(Type type, string? argumentName = null)
    {
        var message = $"'{type}' must be reference type (class).";
        return argumentName.IsNullOrEmpty()
            ? new InvalidOperationException(message)
            : new ArgumentOutOfRangeException(argumentName, message);
    }

    public static Exception MustBeInterface(Type type, string? argumentName = null)
    {
        var message = $"'{type}' must be interface type.";
        return argumentName.IsNullOrEmpty()
            ? new InvalidOperationException(message)
            : new ArgumentOutOfRangeException(argumentName, message);
    }

    public static Exception MustImplement<TExpected>(Type type, string? argumentName = null)
        => MustImplement(type, typeof(TExpected), argumentName);
    public static Exception MustImplement(Type type, Type expectedType, string? argumentName = null)
    {
        var message = $"'{type}' must implement '{expectedType}'.";
        return argumentName.IsNullOrEmpty()
            ? new InvalidOperationException(message)
            : new ArgumentOutOfRangeException(argumentName, message);
    }

    public static Exception MustNotImplement<TExpected>(Type type, string? argumentName = null)
        => MustNotImplement(type, typeof(TExpected), argumentName);
    public static Exception MustNotImplement(Type type, Type expectedType, string? argumentName = null)
    {
        var message = $"'{type}' must not implement '{expectedType}'.";
        return argumentName.IsNullOrEmpty()
            ? new InvalidOperationException(message)
            : new ArgumentOutOfRangeException(argumentName, message);
    }

    public static Exception MustBeAssignableTo<TExpected>(Type type, string? argumentName = null)
        => MustBeAssignableTo(type, typeof(TExpected), argumentName);
    public static Exception MustBeAssignableTo(Type type, Type mustBeAssignableToType, string? argumentName = null)
    {
        var message = $"'{type}' must be assignable to '{mustBeAssignableToType}'.";
        return argumentName.IsNullOrEmpty()
            ? new InvalidOperationException(message)
            : new ArgumentOutOfRangeException(argumentName, message);
    }

    public static Exception MustDiffer(Type type1, Type type2, string argumentName2)
    {
        var message = $"'{type2}' must differ from '{type1}'.";
        return argumentName2.IsNullOrEmpty()
            ? new InvalidOperationException(message)
            : new ArgumentOutOfRangeException(argumentName2, message);
    }

    public static Exception ImplementationNotFound(Type type)
        => new InvalidOperationException($"No implementation is found for type '{type}'.");
    public static Exception MethodNotFound(Type type, string methodName)
        => new InvalidOperationException($"'{type.GetName()}.{methodName}' is not found.");
    public static Exception RpcStyleMethodNotFound(Type type, string methodName)
        => new InvalidOperationException($"'{type.GetName()}.{methodName}' (RPC-style name) is not found.");

    public static Exception ExpressionDoesNotSpecifyAMember(string expression)
        => new ArgumentException($"Expression '{expression}' does not specify a member.");
    public static Exception UnexpectedMemberType(string memberType)
        => new InvalidOperationException($"Unexpected member type: {memberType}");

    public static Exception InvalidListFormat()
        => new FormatException("Invalid list format.");

    public static Exception CircularDependency<T>(T item)
        => new InvalidOperationException($"Circular dependency on {item} found.");

    public static Exception OptionIsNone()
        => new InvalidOperationException("Option is None.");
    public static Exception ApiOptionIsNone()
        => new InvalidOperationException("ApiOption is None.");
    public static Exception IsNone<T>()
        => new InvalidOperationException($"{typeof(T).GetName()} is None.");

    public static Exception TaskIsNotCompleted()
        => new InvalidOperationException("Task is expected to be completed at this point, but it's not.");
    public static Exception TaskIsNeitherFaultedNorCancelled()
        => new InvalidOperationException("Task is neither faulted nor cancelled.");
    public static Exception TaskAwaiterMustThrow()
        => new InvalidOperationException( "Task is faulted or canceled, but its awaiter doesn't throw an exception.");

    public static Exception AsyncStateIsFinal()
        => new InvalidOperationException("AsyncState is expected to be non-final at this point, but it's final.");

    public static Exception PathIsRelative(string? paramName)
        => new ArgumentException("Path is relative.", paramName);

    public static Exception AlreadyDisposed()
        => new ObjectDisposedException("unknown", "The object is already disposed.");
    public static Exception AlreadyDisposed(Type type)
        => new ObjectDisposedException(type.GetName(), "The object is already disposed.");
    public static Exception AlreadyDisposed<T>()
        => AlreadyDisposed(typeof(T));

    public static Exception AlreadyDisposedOrDisposing()
        => new ObjectDisposedException("unknown", "The object is already disposed or disposing.");
    public static Exception AlreadyDisposedOrDisposing(Type type)
        => new ObjectDisposedException(type.GetName(), "The object is already disposed or disposing.");
    public static Exception AlreadyDisposedOrDisposing<T>()
        => AlreadyDisposedOrDisposing(typeof(T));

    public static Exception KeyAlreadyExists()
        => new InvalidOperationException("Specified key already exists.");
    public static Exception KeyAlreadyExists<TEntity>()
        => new InvalidOperationException($"The {typeof(TEntity).GetName()} with the specified key already exists.");
    public static Exception CollectionIsEmpty()
        => new InvalidOperationException("Collection is empty.");
    public static Exception CollectionIsFull()
        => new InvalidOperationException("Collection has reached its capacity.");

    public static Exception AlreadyInvoked(string methodName)
        => new InvalidOperationException($"'{methodName}' can be invoked just once.");
    public static Exception NotInvoked(string methodName)
        => new InvalidOperationException($"'{methodName}' must be invoked first.");
    public static Exception AlreadyInitialized(string? propertyName = null)
        => new InvalidOperationException(propertyName is null
            ? "Already initialized."
            : $"Property {propertyName} is already initialized.");
    public static Exception NotInitialized(string? propertyName = null)
        => new InvalidOperationException(propertyName is null
            ? "Not initialized."
            : $"Property {propertyName} is not initialized.");

    public static Exception AlreadyReadOnly<T>()
        => new InvalidOperationException($"{typeof(T).GetName()} is already transitioned to read-only state.");
    public static Exception AlreadyLocked()
        => new InvalidOperationException("The lock is already acquired by one of callers of the current method.");
    public static Exception AlreadyUsed()
        => new InvalidOperationException("The object was already used somewhere else.");
    public static Exception ProviderAlreadyRegistered<T>()
        => new InvalidOperationException($"The provider for {typeof(T).GetName()} is already registered.");

    public static Exception NotSupported(string message)
        => new NotSupportedException(message);

    public static Exception UnprocessedBatchItem()
        => new InvalidOperationException("This batch item wasn't processed.");

    public static Exception InternalError(string message)
        => new InternalError(message);

    public static Exception Constraint(string message)
        => new InvalidOperationException(message);
    public static Exception Constraint<TTarget>(string message)
        => Constraint(typeof(TTarget), message);
    public static Exception Constraint(Type target, string message)
        => Constraint(target.GetName(), message);
    public static Exception Constraint(string target, string message)
        => Constraint($"Invalid {target}: {message}");

    public static Exception Format(string message)
        => new FormatException(message);
    public static Exception Format<TTarget>(string? value = null)
        => Format(typeof(TTarget), value);
    public static Exception Format(Type target, string? value = null)
        => Format(target.GetName(), value);
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "We jsonify string here, so no reflection is needed")]
    public static Exception Format(string target, string? value)
        => Format($"Invalid {target} format: {(value is null ? "null" : JsonFormatter.Format(value))}");

    public static Exception SizeLimitExceeded()
        => SizeLimitExceeded("Item");
    public static Exception SizeLimitExceeded(string target)
        => new FormatException($"{target} size limit exceeded.");

    public static Exception InvalidVarLengthEncodedValue()
        => Format("Invalid variable length encoded value.");

    public static Exception LZ4EncodeFailed()
        => new InvalidOperationException("LZ4 block encoding failed.");
    public static Exception LZ4DecodeFailed()
        => new FormatException("Invalid or corrupted LZ4 frame.");
    public static Exception UnknownCodecIndex(int index, int codecCount)
        => new FormatException($"Invalid frame: codec index {index}, but there are {codecCount} codecs.");
    public static Exception ZstdEncodeFailed()
        => new InvalidOperationException("Zstandard encoding failed.");
    public static Exception ZstdDecodeFailed()
        => new FormatException("Invalid or corrupted Zstandard frame.");

    public static Exception DeflateEncodeFailed()
        => new InvalidOperationException("Deflate encoding failed.");
    public static Exception DeflateDecodeFailed()
        => new FormatException("Invalid or corrupted deflate frame.");
}
