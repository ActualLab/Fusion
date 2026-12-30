namespace ActualLab.Rpc;

/// <summary>
/// Configures RPC method properties such as name, timeouts, and local execution mode.
/// </summary>
[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method, Inherited = false)]
public sealed class RpcMethodAttribute : Attribute
{
    /// <summary>
    /// Method name.
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// Connect timeout (in seconds) for outbound calls.
    /// <code>double.NaN</code> means "use default".
    /// </summary>
    public double ConnectTimeout { get; set; } = double.NaN;

    /// <summary>
    /// Run timeout (in seconds) for outbound calls.
    /// <code>double.NaN</code> means "use default".
    /// </summary>
    public double RunTimeout { get; set; } = double.NaN;

    /// <summary>
    /// Delay timeout (in seconds) for outbound calls — calls exceeding this are considered delayed.
    /// <code>double.NaN</code> means "use default".
    /// </summary>
    public double DelayTimeout { get; set; } = double.NaN;

    /// <summary>
    /// Cache fallback delay (in seconds) for outbound calls: how long a call that can fall back to a value
    /// it already has - currently a remote compute call with a cached value - waits for a disconnected
    /// peer before serving that value.
    /// <code>double.NaN</code> means "use default".
    /// </summary>
    public double CacheFallbackDelay { get; set; } = double.NaN;

    /// <summary>
    /// Action to take when an outbound call is detected as delayed.
    /// <see cref="RpcDelayedCallAction.Default"/> means "use default".
    /// </summary>
    public RpcDelayedCallAction DelayAction { get; set; } = RpcDelayedCallAction.Default;

    /// <summary>
    /// Shard routing mode.
    /// </summary>
    public RpcLocalExecutionMode LocalExecutionMode { get; set; } = RpcLocalExecutionMode.Default;

    /// <summary>
    /// Controls outbound call behavior for connection waiting, reconnection, and resending.
    /// When it isn't set, the method uses the service's mode, which is
    /// <see cref="RpcRemoteExecutionMode.Default"/> (all flags set) by default.
    /// NoWait methods always use <c>0</c> regardless of this setting.
    /// Compute methods must use <see cref="RpcRemoteExecutionMode.Default"/>.
    /// </summary>
    public RpcRemoteExecutionMode RemoteExecutionMode {
        get;
        set {
            field = value;
            HasRemoteExecutionMode = true;
        }
    } = RpcRemoteExecutionMode.Default;

    /// <summary>
    /// Indicates whether <see cref="RemoteExecutionMode"/> is set explicitly.
    /// When it isn't, the method uses the service's mode.
    /// </summary>
    public bool HasRemoteExecutionMode { get; private set; }
}
