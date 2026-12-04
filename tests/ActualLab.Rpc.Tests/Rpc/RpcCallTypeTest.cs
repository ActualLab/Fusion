using ActualLab.Internal;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcCallTypeTest(ITestOutputHelper @out) : TestBase(@out)
{
    // The registry has 8 slots, and nothing else registers this one
    private const byte CustomId = 7;

    [Fact]
    public void SettingCallTypeShouldResetItsFactoryType()
    {
        // act
        var regular = RpcCallTypes.Regular;
        var inbound = regular with { InboundCallType = typeof(CustomInboundCall<>) };
        var outbound = regular with { OutboundCallType = typeof(CustomOutboundCall<>) };

        // assert
        regular.InboundCallFactoryType.Should().Be(typeof(RpcCallType.InboundCallFactory<>));
        regular.OutboundCallFactoryType.Should().Be(typeof(RpcCallType.OutboundCallFactory<>));
        inbound.InboundCallFactoryType.Should().BeNull();
        inbound.OutboundCallFactoryType.Should().Be(typeof(RpcCallType.OutboundCallFactory<>));
        outbound.InboundCallFactoryType.Should().Be(typeof(RpcCallType.InboundCallFactory<>));
        outbound.OutboundCallFactoryType.Should().BeNull();
    }

    [Fact]
    public async Task RegularCallTypeShouldUseItsFactoryTypes()
    {
        // arrange
        var methodDef = await GetMethodDef();

        // act
        var inboundFactory = RpcInboundCall.GetFactory(methodDef, RpcCallTypes.Regular.Id);
        var outboundFactory = RpcOutboundCall.GetFactory(methodDef, RpcCallTypes.Regular.Id);

        // assert
        GetFactoryType(inboundFactory).Should().Be(typeof(RpcCallType.InboundCallFactory<>));
        GetFactoryType(outboundFactory).Should().Be(typeof(RpcCallType.OutboundCallFactory<>));
    }

    [Fact]
    public async Task CallTypeWithoutFactoryTypeShouldUseItsConstructor()
    {
        // arrange
        var isRegistered = RpcCallTypes.Register(new RpcCallType(CustomId) {
            InboundCallType = typeof(CustomInboundCall<>),
            OutboundCallType = typeof(CustomOutboundCall<>),
        });
        isRegistered.Should().BeTrue();
        var methodDef = await GetMethodDef();

        // act
        var inboundFactory = RpcInboundCall.GetFactory(methodDef, CustomId);
        var outboundFactory = RpcOutboundCall.GetFactory(methodDef, CustomId);

        // assert
        inboundFactory.GetType().GenericTypeArguments[1].Should()
            .Be(typeof(CustomInboundCall<>).MakeGenericType(methodDef.UnwrappedReturnType));
        outboundFactory.GetType().GenericTypeArguments[1].Should()
            .Be(typeof(CustomOutboundCall<>).MakeGenericType(methodDef.UnwrappedReturnType));
    }

    [Fact]
    public void RegisterShouldRejectInvalidFactoryType()
    {
        // act
        var act = () => RpcCallTypes.Register(new RpcCallType(CustomId) {
            InboundCallFactoryType = typeof(CustomInboundCall<>),
        });

        // assert
        act.Should().Throw<InternalError>();
    }

    // Private methods

    private static async Task<RpcMethodDef> GetMethodDef()
    {
        var services = new ServiceCollection();
        services.AddRpc();
        await using var c = services.BuildServiceProvider();
        return c.RpcHub().ServiceRegistry.SelectMany(s => s.Methods).First();
    }

    // The delegate's method is a lambda declared in the factory type
    private static Type GetFactoryType(Delegate factory)
        => factory.Method.DeclaringType!.DeclaringType!.GetGenericTypeDefinition();

    // Nested types

    public sealed class CustomInboundCall<TResult>(RpcInboundContext context) : RpcInboundCall<TResult>(context);
    public sealed class CustomOutboundCall<TResult>(RpcOutboundContext context) : RpcOutboundCall<TResult>(context);
}
