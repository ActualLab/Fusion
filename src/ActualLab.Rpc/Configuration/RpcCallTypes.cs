using ActualLab.Caching;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Internal;

namespace ActualLab.Rpc;

/// <summary>
/// Registry of <see cref="RpcCallType"/> instances, mapping call type IDs to their definitions.
/// </summary>
public static class RpcCallTypes
{
#if NET9_0_OR_GREATER
    private static readonly Lock StaticLock = new();
#else
    private static readonly object StaticLock = new();
#endif
    private static readonly RpcCallType?[] Registry;

    public static readonly RpcCallType Regular = new(RpcCallTypeIds.Regular);

    static RpcCallTypes()
    {
        Registry = new RpcCallType?[8];
        Registry[Regular.Id] = Regular;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RpcCallType Resolve(byte callTypeId)
        => Registry[callTypeId] ?? throw Errors.UnknownCallType(callTypeId);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static RpcCallType? Get(byte callTypeId)
        => Registry[callTypeId];

    public static string GetDescription(byte callTypeId)
        => Get(callTypeId) is { } callType
            ? callType.ToString()
            : $"{callTypeId}: Unknown";

    public static bool Register(RpcCallType callType)
    {
        var ict = callType.InboundCallType;
        if (!typeof(RpcInboundCall).IsAssignableFrom(ict) || !ict.IsGenericType || ict.GetGenericArguments().Length != 1)
            throw ActualLab.Internal.Errors.InternalError("InboundCallType must be an open generic descendant of RpcInboundCall<>.");

        var oct = callType.OutboundCallType;
        if (!typeof(RpcOutboundCall).IsAssignableFrom(oct) || !oct.IsGenericType || oct.GetGenericArguments().Length != 1)
            throw ActualLab.Internal.Errors.InternalError("OutboundCallType must be an open generic descendant of RpcOutboundCall<>.");

        if (callType.InboundCallFactoryType is { } icft && !IsFactoryType(icft))
            throw ActualLab.Internal.Errors.InternalError(
                "InboundCallFactoryType must be an open generic descendant of GenericInstanceFactory.");
        if (callType.OutboundCallFactoryType is { } ocft && !IsFactoryType(ocft))
            throw ActualLab.Internal.Errors.InternalError(
                "OutboundCallFactoryType must be an open generic descendant of GenericInstanceFactory.");

        if (Get(callType.Id) is not null) return false;

        lock (StaticLock) {
            if (Get(callType.Id) is not null) return false;

            Registry[callType.Id] = callType;
            return true;
        }
    }

    // Private methods

    private static bool IsFactoryType(Type type)
        => typeof(GenericInstanceFactory).IsAssignableFrom(type)
            && type.IsGenericTypeDefinition
            && type.GetGenericArguments().Length == 1;
}
