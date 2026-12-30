using ActualLab.Caching;
using ActualLab.Interception;
using ActualLab.Interception.Serialization;
using ActualLab.Internal;
using ActualLab.OS;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc;

#pragma warning disable CA2214 // Do not call overridable methods in constructors

/// <summary>
/// Describes a single RPC method, including its name, kind, serialization, timeouts, and call pipeline.
/// </summary>
public partial class RpcMethodDef : MethodDef
{
    // These are strings because ActualLab.Rpc must not reference ActualLab.CommandR (it's the other way around).
    // ActualLab.Tests.CommandR.BackendCommandGateTest pins them to the actual FullName values.
    public static string CommandInterfaceFullName { get; set; } = "ActualLab.CommandR.ICommand";
    public static string BackendCommandInterfaceFullName { get; set; } = "ActualLab.CommandR.Commands.IBackendCommand";

    private static readonly HashSet<string> StreamingMethodNames
        = new(StringComparer.Ordinal) { "Ack", "AckEnd", "B", "I", "End" };
    private static readonly ConcurrentDictionary<Type, (bool, bool)> IsCommandTypeCache
        = new(HardwareInfo.ProcessorCountPo2, 131);

    private readonly int[] _polymorphicArgumentIndexes = [];
    private readonly int[] _abstractParameterIndexes = [];

    protected ILogger Log => field ??= Hub.Services.LogFor(GetType());

    public readonly RpcHub Hub;
    public readonly RpcServiceDef Service;

    public string Name {
        get;
        init {
            if (value.IsNullOrEmpty())
                throw new ArgumentOutOfRangeException(nameof(value));

            field = value;
            FullName = ComposeFullName(Service.Name, value);
            Ref = new RpcMethodRef(FullName, this);
        }
    }

    public new readonly string FullName = "";
    public readonly RpcMethodRef Ref;

    public RpcCallType CallType { get; init; } = RpcCallTypes.Regular;
    public readonly bool NoWait;
    // The caller chooses the actual type of these arguments, so any of them may turn out to be a backend command.
    // Unlike PolymorphicArgumentIndexes, this includes [RpcSerializable] types and excludes arrays.
    public ReadOnlySpan<int> AbstractParameterIndexes => _abstractParameterIndexes;
    public bool HasAbstractParameters => _abstractParameterIndexes.Length != 0;
    // The arguments serialized with their actual type, see ArgumentListSerializer.IsPolymorphic
    public ReadOnlySpan<int> PolymorphicArgumentIndexes => _polymorphicArgumentIndexes;
    public bool HasPolymorphicArguments => _polymorphicArgumentIndexes.Length != 0;
    public readonly bool HasPolymorphicResult;
    public bool IsSystem => Kind is RpcMethodKind.System;
    public readonly bool IsBackend;
    public readonly RpcMethodKind Kind;
    public readonly RpcSystemMethodKind SystemMethodKind;
    public RpcMethodAttribute? Attribute { get; protected set; }
    public LegacyNames LegacyNames { get; init; } = LegacyNames.Empty;
    public RpcCallTracer? Tracer { get; init; }
    public PropertyBag Properties { get; protected set; }

    [UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "We assume RPC-related code is fully preserved")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "We assume RPC-related code is fully preserved")]
    public RpcMethodDef(RpcServiceDef service, MethodInfo methodInfo)
        : base(service.Type, methodInfo)
    {
        Service = service;
        Hub = service.Hub;
        NoWait = UnwrappedReturnType == typeof(RpcNoWait);
        Name = MethodInfo.GetRpcStyleName();
        HasPolymorphicResult = ArgumentListSerializer.IsPolymorphic(UnwrappedReturnType);

        var hasBackendCommand = false;
        var polymorphicArgumentIndexes = ArrayBuffer<int>.Lease(mustClean: false, ParameterTypes.Length);
        var abstractParameterIndexes = ArrayBuffer<int>.Lease(mustClean: false, ParameterTypes.Length);
        try {
            for (var i = 0; i < ParameterTypes.Length; i++) {
                var parameterType = ParameterTypes[i];
                hasBackendCommand |= IsCommandType(parameterType, out var isBackendCommand) && isBackendCommand;
                if (ArgumentListSerializer.IsPolymorphic(parameterType))
                    polymorphicArgumentIndexes.Add(i);
                if (parameterType.IsAbstract || parameterType == typeof(object))
                    abstractParameterIndexes.Add(i);
            }
            if (polymorphicArgumentIndexes.Count != 0)
                _polymorphicArgumentIndexes = polymorphicArgumentIndexes.ToArray();
            if (abstractParameterIndexes.Count != 0)
                _abstractParameterIndexes = abstractParameterIndexes.ToArray();
        }
        finally {
            polymorphicArgumentIndexes.Release();
            abstractParameterIndexes.Release();
        }

        if (!IsAsyncMethod) { // Invalid method
            IsValid = false;
            return;
        }

        if (service.IsSystem) { // System method
            Kind = RpcMethodKind.System;
            SystemMethodKind = service.Type == typeof(IRpcSystemCalls)
                ? MethodInfo.Name switch {
                    nameof(IRpcSystemCalls.Ok) => RpcSystemMethodKind.Ok,
                    nameof(IRpcSystemCalls.Error) => RpcSystemMethodKind.Error,
                    nameof(IRpcSystemCalls.Cancel) => RpcSystemMethodKind.Cancel,
                    nameof(IRpcSystemCalls.M) => RpcSystemMethodKind.Match,
                    nameof(IRpcSystemCalls.NotFound) => RpcSystemMethodKind.NotFound,
                    nameof(IRpcSystemCalls.I) => RpcSystemMethodKind.Item,
                    nameof(IRpcSystemCalls.B) => RpcSystemMethodKind.Batch,
                    _ => StreamingMethodNames.Contains(methodInfo.Name)
                        ? RpcSystemMethodKind.OtherStreaming
                        : RpcSystemMethodKind.OtherNonStreaming,
                }
                : RpcSystemMethodKind.OtherNonStreaming;
            return;
        }

        // Non-system method
        Attribute = MethodInfo.GetCustomAttribute<RpcMethodAttribute>(inherit: false);
        if (Attribute?.Name is { } name && !name.IsNullOrEmpty())
            Name = name;
#pragma warning disable CA2214
        // ReSharper disable once VirtualMemberCallInConstructor
        Kind = GetMethodKind(out var isBackend);
#pragma warning restore CA2214
        IsBackend = service.IsBackend || isBackend || hasBackendCommand;
        LocalExecutionMode = (Attribute?.LocalExecutionMode ?? RpcLocalExecutionMode.Default)
            .Or(Service.LocalExecutionMode);
        RemoteExecutionMode = NoWait ? 0
            : Attribute is { HasRemoteExecutionMode: true } ? Attribute.RemoteExecutionMode
            : Service.RemoteExecutionMode;
        LegacyNames = new LegacyNames(MethodInfo, $":{ParameterTypes.Length}");

        // Call tracing
        Tracer = Hub.DiagnosticsOptions.CallTracerFactory.Invoke(this);
    }

    /// <summary>
    /// This method is called after the constructor, but only when <see cref="MethodDef.IsValid"/> is true.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2055", Justification = "We assume GenericInstanceFactory descendants' methods are preserved.")]
    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "We assume GenericInstanceFactory descendants' methods are preserved.")]
    [UnconditionalSuppressMessage("Trimming", "IL2077", Justification = "We assume GenericInstanceFactory descendants' methods are preserved.")]
    [UnconditionalSuppressMessage("Trimming", "IL3050", Justification = "We assume GenericInstanceFactory descendants' methods are preserved.")]
    public virtual void InitializeOverridableProperties()
    {
        // We assume that at that moment CallType is already set for this MethodDef

        // Outbound call properties

        OutboundCallFactory = RpcOutboundCall.GetFactory(this);
        OutboundCallTimeouts = Hub.OutboundCallOptions.TimeoutsProvider.Invoke(this);
        OutboundCallRouter = IsSystem
            ? _ => throw Errors.InternalError("All system calls must be pre-routed.")
            : Hub.OutboundCallOptions.RouterFactory.Invoke(this);
        LocalExecutionMode = LocalExecutionMode.Or(GetDefaultLocalExecutionMode());

        // Inbound call properties

        if (!IsSystem && !Service.HasServer)
            return; // Pure clients shouldn't waste any time on building the inbound call pipeline

        InboundCallFactory = RpcInboundCall.GetFactory(this);
        if (IsSystem || NoWait)
            MiddlewareFilter = _ => false; // Middlewares are unused for System and NoWait calls

        if (IsSystem) {
            InboundCallInvoker = GetCachedFunc<Func<RpcInboundCall, Task>>(typeof(InboundCallServerInvokerFactory<>));
        }
        else {
            InboundCallInvoker = GetCachedFunc<Func<RpcInboundCall, Task>>(typeof(InboundCallServerInvokerFactory<>));
            InboundCallInvoker = GetCachedFunc<Func<RpcInboundCall, Task>>(typeof(InboundCallMiddlewareInvokerFactory<>));
        }
    }

    public override string ToString()
        => _toStringCached ??= ToString(useShortName: false);

    public string ToString(bool useShortName)
    {
        var arguments = ParameterTypes.Select(t => t.GetName()).ToDelimitedString();
        var returnType = UnwrappedReturnType.GetName();
        return  $"'{(useShortName ? Name : FullName)}': ({arguments}) -> {returnType}{(IsValid ? "" : " - invalid")}";
    }

    // Protected methods

    protected virtual RpcMethodKind GetMethodKind(out bool isBackend)
    {
        if (NoWait) {
            isBackend = false;
            return RpcMethodKind.Other;
        }

        var parameterTypes = ParameterTypes;
        if (parameterTypes.Length == 2 && parameterTypes[1] == typeof(CancellationToken))
            return IsCommandType(parameterTypes[0], out isBackend)
                ? RpcMethodKind.Command
                : RpcMethodKind.Query;

        isBackend = false;
        return RpcMethodKind.Query;
    }

    protected TResult GetCachedFunc<TResult>(Type factoryType)
        => GenericInstanceCache.Get<Func<RpcMethodDef, TResult>>(factoryType, UnwrappedReturnType).Invoke(this);
}
