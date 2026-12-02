namespace ActualLab.Resilience;

#pragma warning disable SYSLIB0051

/// <summary>
/// Indicates that a value was requested from a disposed source (e.g. a disposed state or service),
/// which is never going to produce it.
/// </summary>
[Serializable]
public class SourceDisposedException : ObjectDisposedException, ITerminalException
{
    public SourceDisposedException()
        : this(null, null) { }
    public SourceDisposedException(string? message)
        : this(message, null) { }
    public SourceDisposedException(string? message, Exception? innerException)
        : base(message ?? "The source is disposed.", innerException) { }

    [Obsolete("Obsolete")]
    protected SourceDisposedException(SerializationInfo info, StreamingContext context)
        : base(info, context) { }
}
