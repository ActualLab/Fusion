using ActualLab.Fusion.Client;
using ActualLab.Fusion.Interception;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests;

// ConsolidationDelay is honored by ComputeMethodFunction, i.e. by locally computed compute methods.
// Local and Server services always compute their methods that way, and a Client just consumes
// the value its producer already consolidated - so all of them are fine. A Distributed service is not:
// its methods are served by RemoteComputeMethodFunction even when the routing resolves to
// the local peer, and that one always produces a plain ComputeMethodComputed.

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ConsolidationValidationTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    private const string ExpectedMessage = "*ConsolidationDelay cannot be used on*Distributed service*";

    [Fact]
    public void InvalidationDelayIsRejected()
    {
        // arrange
        var services = CreateServices(s => s.AddFusion().AddComputeService<DelayedConsolidatingService>());

        // act
        var act = () => services.GetRequiredService<DelayedConsolidatingService>();

        // assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*both ConsolidationDelay and InvalidationDelay*");
    }

    [Fact]
    public void LocalRegistrationIsAccepted()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddService<IConsolidatingCounter, ConsolidatingCounter>(RpcServiceMode.Local);

        // assert
        act.Should().NotThrow();
    }

    [Fact]
    public void ServerRegistrationIsAccepted()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddServer<IConsolidatingCounter, ConsolidatingCounter>();

        // assert
        act.Should().NotThrow();
    }

    [Fact]
    public void ClientRegistrationIsAccepted()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddClient<IConsolidatingCounter>();

        // assert
        act.Should().NotThrow();
    }

    [Fact]
    public void ServerAndClientRegistrationIsAccepted()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddServerAndClient<IConsolidatingCounter, ConsolidatingCounter>();

        // assert
        act.Should().NotThrow();
    }

    [Fact]
    public void DistributedRegistrationIsRejected()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddDistributedService<IConsolidatingCounter, ConsolidatingCounter>();

        // assert
        act.Should().Throw<InvalidOperationException>().WithMessage(ExpectedMessage);
    }

    [Fact]
    public void DistributedRegistrationShouldRejectConsolidationDeclaredByImplementation()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddDistributedService<IPlainCounter, ConsolidatingPlainCounter>();

        // assert
        act.Should().Throw<InvalidOperationException>().WithMessage(ExpectedMessage);
    }

    [Fact]
    public void DistributedRegistrationShouldAcceptLocalConsolidatingOverload()
    {
        // arrange
        var fusion = new ServiceCollection().AddFusion();

        // act
        var act = () => fusion.AddDistributedService<IPlainCounter, LocallyConsolidatingPlainCounter>();

        // assert
        act.Should().NotThrow();
    }

    [Fact]
    public void RemoteComputeMethodAttributeIsRejected()
    {
        // act
        // This one is rejected by ComputedOptions.Get, i.e. when the service proxy is built
        var act = () => CreateServices(s => s.AddFusion().AddClient<IRemoteConsolidatingCounter>())
            .GetRequiredService<IRemoteConsolidatingCounter>();

        // assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ConsolidationDelay cannot be used with RemoteComputeMethodAttribute*");
    }

    [Fact]
    public async Task ServerRegistrationConsolidates()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServer<IConsolidatingCounter, ConsolidatingCounter>());
        var counter = (ConsolidatingCounter)services.GetRequiredService<IConsolidatingCounter>();
        counter.Set("a", 1);

        // act + assert: capture
        var c0 = (ConsolidatingComputed<int>)await Computed.Capture(() => counter.Get("a"));
        c0.Value.Should().Be(1);

        // act + assert: the same value
        counter.Set("a", 1); // Same value -> the invalidation is swallowed
        await (c0.WhenConsolidated ?? Task.CompletedTask);
        c0.IsConsistent().Should().BeTrue();

        // act + assert: a different value
        counter.Set("a", 2); // Different value -> the invalidation propagates
        await (c0.WhenConsolidated ?? Task.CompletedTask);
        c0.IsConsistent().Should().BeFalse();
    }

    [Fact]
    public async Task NoConsolidationDelayProducesPlainComputed()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServer<IPlainCounter, PlainCounter>());
        var counter = services.GetRequiredService<IPlainCounter>();

        // act
        var computed = await Computed.Capture(() => counter.Get("abc"));

        // assert
        computed.Should().BeOfType<ComputeMethodComputed<int>>();
        computed.Value.Should().Be(3);
    }

    [Fact]
    public async Task ProtectedConsolidationWorksOnLocallyHostedRpcService()
    {
        // arrange
        await using var services = CreateServices(s => {
            s.AddFusion().AddDistributedService<IHiddenConsolidatingCounter, HiddenConsolidatingCounter>();
            s.AddSingleton<RpcOutboundCallOptions>(_ => RpcOutboundCallOptions.Default with {
                RouterFactory = _ => static _ => RpcRef.Local,
            });
        });
        var counter = (HiddenConsolidatingCounter)services.GetRequiredService<IHiddenConsolidatingCounter>();
        await counter.Set("a", 1);

        // act + assert: the RPC-exposed method
        // The RPC-exposed method is served by RemoteComputeMethodFunction even when it's computed locally
        var computed = await Computed.Capture(() => counter.Get("a"));
        computed.Should().BeOfType<ComputeMethodComputed<int>>();
        computed.Value.Should().Be(1);

        // act + assert: the protected method
        // ... but the protected compute method it derives from still consolidates
        var consolidated = (ConsolidatingComputed<int>)await counter.CaptureConsolidated("a");
        consolidated.Value.Should().Be(1);
        consolidated.Options.ConsolidationDelay.Should().Be(TimeSpan.Zero);

        // act + assert: the same value
        await counter.Set("a", 1); // Same value -> no invalidation
        await (consolidated.WhenConsolidated ?? Task.CompletedTask);
        consolidated.IsConsistent().Should().BeTrue();
        computed.IsConsistent().Should().BeTrue();

        // act + assert: a different value
        await counter.Set("a", 2); // Different value -> invalidation
        await (consolidated.WhenConsolidated ?? Task.CompletedTask);
        consolidated.IsConsistent().Should().BeFalse();
    }

    [Fact]
    public async Task ServerConsolidationSuppressesClientInvalidation()
    {
        // arrange
        await using var services = CreateServices(
            s => s.AddFusion().AddServerAndClient<IConsolidatingCounter, ConsolidatingCounter>());
        var server = (ConsolidatingCounter)services.GetRequiredService<IConsolidatingCounter>();
        var client = services.RpcHub().GetClient<IConsolidatingCounter>();
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        await connection.ClientPeer.WhenConnected();
        server.Set("a", 1);

        // act + assert: capture
        // ConsolidationDelay is inert on the client - it just consumes the consolidated value
        var clientComputed = await Computed.Capture(() => client.Get("a"));
        clientComputed.Should().BeAssignableTo<IRemoteComputed>();
        clientComputed.Value.Should().Be(1);

        // act + assert: the same value
        server.Set("a", 1); // Same value -> the server swallows its own invalidation
        await Delay(0.5);
        clientComputed.IsConsistent().Should().BeTrue(); // ... so the client never hears about it

        // act + assert: a different value
        server.Set("a", 2); // Different value -> the invalidation reaches the client
        await clientComputed.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(5));
        clientComputed.IsConsistent().Should().BeFalse();
    }
}
