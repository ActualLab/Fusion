using ActualLab.Caching;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Rpc;

/// <summary>
/// Identifies an RPC call type and its corresponding inbound/outbound call implementation types.
/// </summary>
public sealed record RpcCallType(byte Id)
{
    // Setting InboundCallType / OutboundCallType resets the matching factory type below,
    // so a factory type has to be set after the call type it creates
    public Type InboundCallType {
        get;
        init {
            field = value;
            InboundCallFactoryType = null;
        }
    } = typeof(RpcInboundCall<>);

    public Type OutboundCallType {
        get;
        init {
            field = value;
            OutboundCallFactoryType = null;
        }
    } = typeof(RpcOutboundCall<>);

    // Optional: open generic GenericInstanceFactory descendants producing Func<RpcInboundContext, RpcInboundCall>
    // and Func<RpcOutboundContext, RpcOutboundCall>. The call type's constructor delegate is used when it's null.
    public Type? InboundCallFactoryType { get; init; } = typeof(InboundCallFactory<>);
    public Type? OutboundCallFactoryType { get; init; } = typeof(OutboundCallFactory<>);

    public Func<byte, bool> DowngradeValidator { get; init; } = static _ => false;

    public override string ToString()
        => $"{Id}: {InboundCallType.GetName()} / {OutboundCallType.GetName()}";

    // Nested types

    /// <summary>
    /// Factory that creates <see cref="RpcInboundCall{TResult}"/> constructor delegates.
    /// </summary>
    public sealed class InboundCallFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<RpcInboundContext, RpcInboundCall>)(
                static context => new RpcInboundCall<T>(context));
    }

    /// <summary>
    /// Factory that creates <see cref="RpcOutboundCall{TResult}"/> constructor delegates.
    /// </summary>
    public sealed class OutboundCallFactory<T> : GenericInstanceFactory, IGenericInstanceFactory<T>
    {
        public override object Generate()
            => (Func<RpcOutboundContext, RpcOutboundCall>)(
                static context => new RpcOutboundCall<T>(context));
    }
}
