using ActualLab.Caching;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Fusion.Client.Internal;

/// <summary>
/// Registers the RPC call type that invalidates a compute method's result instead of producing it.
/// </summary>
public static class RpcInvalidateCallType
{
    public const byte Id = RpcCallTypeIds.Invalidate;
    public static readonly RpcCallType Value;

    static RpcInvalidateCallType()
    {
        Value = new RpcCallType(Id) {
            InboundCallType = typeof(RpcInboundInvalidateCall<>),
            InboundCallFactoryType = typeof(InboundCallFactory<>),
            // Nothing to track on the caller's side: this one behaves like a Regular call
            OutboundCallType = typeof(RpcOutboundCall<>),
            OutboundCallFactoryType = typeof(RpcCallType.OutboundCallFactory<>),
        };
        RpcCallTypes.Register(Value);
    }

    // Nested types

    /// <summary>
    /// Factory that creates <see cref="RpcInboundInvalidateCall{TResult}"/> constructor delegates.
    /// </summary>
    public sealed class InboundCallFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<RpcInboundContext, RpcInboundCall>)(
                static context => new RpcInboundInvalidateCall<T>(context));
    }
}
