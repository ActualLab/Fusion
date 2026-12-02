using ActualLab.Caching;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Fusion.Client.Internal;

/// <summary>
/// Registers the Fusion-specific RPC call type for compute calls.
/// </summary>
public static class RpcComputeCallType
{
    public const byte Id = RpcCallTypeIds.Compute;
    public static readonly RpcCallType Value;

    static RpcComputeCallType()
    {
        Value = new RpcCallType(Id) {
            InboundCallType = typeof(RpcInboundComputeCall<>),
            InboundCallFactoryType = typeof(InboundCallFactory<>),
            OutboundCallType = typeof(RpcOutboundComputeCall<>),
            OutboundCallFactoryType = typeof(OutboundCallFactory<>),
            DowngradeValidator = static callTypeId
                => callTypeId is RpcCallTypeIds.Regular or RpcCallTypeIds.Invalidate,
        };
        RpcCallTypes.Register(Value);
    }

    // Nested types

    /// <summary>
    /// Factory that creates <see cref="RpcInboundComputeCall{TResult}"/> constructor delegates.
    /// </summary>
    public sealed class InboundCallFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<RpcInboundContext, RpcInboundCall>)(
                static context => new RpcInboundComputeCall<T>(context));
    }

    /// <summary>
    /// Factory that creates <see cref="RpcOutboundComputeCall{TResult}"/> constructor delegates.
    /// </summary>
    public sealed class OutboundCallFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<RpcOutboundContext, RpcOutboundCall>)(
                static context => new RpcOutboundComputeCall<T>(context));
    }
}
