using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

public class RpcBackendCommandGateTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddCommander().AddService<TestBackendGateHandlers>();
        services.AddRpc().AddServerAndClient<ITestBackendGateService, TestBackendGateService>();
    }

    [Fact]
    public async Task BackendCommandParameterMakesMethodBackendOnly()
    {
        // arrange
        await using var services = CreateServices();
        var serviceDef = services.RpcHub().ServiceRegistry[typeof(ITestBackendGateService)];

        // act + assert
        serviceDef.IsBackend.Should().BeFalse();
        serviceDef["OnBackend:2"].IsBackend.Should().BeTrue();
        serviceDef["OnAny:2"].IsBackend.Should().BeFalse();
        serviceDef["DescribeBackend:2"].IsBackend.Should().BeTrue();
        serviceDef["Describe:2"].IsBackend.Should().BeFalse();
    }

    [Fact]
    public async Task BackendCommandArgumentIsRejectedOnNonBackendPeer()
    {
        // arrange
        await using var services = CreateServices();
        var testClient = services.GetRequiredService<RpcTestClient>();
        var frontPeer = testClient.GetConnection(x => !x.IsBackend).ClientPeer;
        var backendPeer = testClient.GetConnection(x => x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestBackendGateService>();
        await frontPeer.WhenConnected();
        await backendPeer.WhenConnected();

        // act + assert: allowed calls
        using (new RpcOutboundCallSetup(frontPeer).Activate())
            (await client.Describe("", new BackendGate_Public("ok"))).Should().Be(nameof(BackendGate_Public));
        using (new RpcOutboundCallSetup(backendPeer).Activate())
            (await client.Describe("", new BackendGate_DerivedBackend("ok")))
                .Should().Be(nameof(BackendGate_DerivedBackend));

        // act: a derived backend command over a non-backend peer
        Result<string> result;
        using (new RpcOutboundCallSetup(frontPeer).Activate())
            result = await client.Describe("", new BackendGate_DerivedBackend("evil")).ResultAwait();

        // assert
        result.Error.Should().BeOfType<NotSupportedException>();
    }

    [Theory]
    [InlineData(nameof(IParameterKindService.Concrete), false, false)]
    [InlineData(nameof(IParameterKindService.Abstract), true, true)]
    [InlineData(nameof(IParameterKindService.Object), true, true)]
    [InlineData(nameof(IParameterKindService.AbstractArray), true, false)]
    [InlineData(nameof(IParameterKindService.RpcSerializable), false, true)]
    public async Task PolymorphicAndAbstractParametersShouldBeDetected(
        string methodName, bool isPolymorphic, bool isAbstract)
    {
        // arrange
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLogging();
        serviceCollection.AddRpc().AddClient<IParameterKindService>();
        await using var services = serviceCollection.BuildServiceProvider();

        // act
        var methodDef = services.RpcHub().ServiceRegistry[typeof(IParameterKindService)]
            .Methods.Single(x => x.MethodInfo.Name == methodName);

        // assert
        methodDef.PolymorphicArgumentIndexes.ToArray().Should().Equal(isPolymorphic ? [1] : []);
        methodDef.AbstractParameterIndexes.ToArray().Should().Equal(isAbstract ? [1] : []);
        methodDef.HasPolymorphicArguments.Should().Be(isPolymorphic);
        methodDef.HasAbstractParameters.Should().Be(isAbstract);
    }

    [Fact]
    public void SystemCommandShouldBeBackendCommand()
    {
        // act + assert
        typeof(IBackendCommand<Unit>).IsAssignableFrom(typeof(ISystemCommand)).Should().BeTrue();
        RpcMethodDef.IsCommandType(typeof(ISystemCommand), out var isBackendCommand).Should().BeTrue();
        isBackendCommand.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalCommandShouldNotRunViaRpc(bool isBackend)
    {
        // arrange
        await using var services = CreateServices();
        var peer = services.GetRequiredService<RpcTestClient>()
            .GetConnection(x => x.IsBackend == isBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestBackendGateService>();

        // act
        Result<string> anyResult;
        using (new RpcOutboundCallSetup(peer).Activate())
            anyResult = await client.OnAny(new BackendGate_Local("evil")).ResultAwait();
        Result<string> localResult;
        using (new RpcOutboundCallSetup(peer).Activate())
            localResult = await client.OnLocal(new BackendGate_Local("evil")).ResultAwait();

        // assert
        anyResult.Error.Should().BeOfType<NotSupportedException>()
            .Which.Message.Should().Contain("cannot run via RPC");
        localResult.Error.Should().BeOfType<NotSupportedException>()
            .Which.Message.Should().Contain("cannot run via RPC");
    }

    [Fact]
    public async Task BackendCommandMethodIsRejectedOnNonBackendPeer()
    {
        // arrange
        await using var services = CreateServices();
        var frontPeer = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestBackendGateService>();
        await frontPeer.WhenConnected();

        // act
        using var _ = new RpcOutboundCallSetup(frontPeer).Activate();
        var result = await client.OnBackend(new BackendGate_Backend("x")).ResultAwait();

        // assert
        result.Error.Should().BeOfType<RpcException>();
    }

    [Fact]
    public async Task DerivedBackendCommandIsRejectedOnNonBackendPeer()
    {
        // arrange
        await using var services = CreateServices();
        var testClient = services.GetRequiredService<RpcTestClient>();
        var frontPeer = testClient.GetConnection(x => !x.IsBackend).ClientPeer;
        var backendPeer = testClient.GetConnection(x => x.IsBackend).ClientPeer;
        var client = services.RpcHub().GetClient<ITestBackendGateService>();
        await frontPeer.WhenConnected();
        await backendPeer.WhenConnected();

        // act + assert: allowed calls
        using (new RpcOutboundCallSetup(frontPeer).Activate())
            (await client.OnAny(new BackendGate_Public("ok"))).Should().Be("public:ok");
        using (new RpcOutboundCallSetup(backendPeer).Activate())
            (await client.OnAny(new BackendGate_DerivedBackend("ok"))).Should().Be("backend:ok");

        // act: a derived backend command over a non-backend peer
        // OnAny declares the non-backend base type, so the method-level gate lets this through -
        // only the runtime-type check in RpcInboundCommandHandler can reject it.
        Result<string> result;
        using (new RpcOutboundCallSetup(frontPeer).Activate())
            result = await client.OnAny(new BackendGate_DerivedBackend("evil")).ResultAwait();

        // assert
        result.Error.Should().BeOfType<NotSupportedException>();
    }

    // Nested types

    public interface IParameterKindService : IRpcService
    {
        public Task Concrete(int index, string value);
        public Task Abstract(int index, BackendGateCommand value);
        public Task Object(int index, object value);
        public Task AbstractArray(int index, BackendGateCommand[] value);
        public Task RpcSerializable(int index, IRpcSerializableValue value);
    }

    [RpcSerializable]
    public interface IRpcSerializableValue;
}
