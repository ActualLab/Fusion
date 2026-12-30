using ActualLab.CommandR.Operations;
using ActualLab.Fusion.Operations.Internal;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Interception;

namespace ActualLab.Fusion.Tests;

[Regression]
public class InvalidationCallTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task FailingValueTaskMethodShouldFailTheCall()
    {
        // arrange
        await using var services = CreateServices(s => s.AddFusion().AddService<ICallTester, CallTester>());
        var handler = services.GetRequiredService<FusionOperationCompletionHandler>();
        var tester = services.GetRequiredService<ICallTester>();
        var method = typeof(ICallTester).GetMethod(nameof(ICallTester.Fail))!;
        var call = ServiceCall.New(typeof(ICallTester), method, ArgumentList.New(CancellationToken.None));

        // act + assert
        // Unlike the local pass, the routed one throws
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => handler.ApplyRoutedInvalidations([call]).WaitAsync(TimeSpan.FromSeconds(10)));
        ((CallTester)tester).FailCount.Should().Be(1);
    }

    [Fact]
    public async Task PrivateOverloadShouldNotMakeTheCallAmbiguous()
    {
        // arrange
        await using var services = CreateServices(s => s.AddFusion().AddService<ICallTester, CallTester>());
        var handler = services.GetRequiredService<FusionOperationCompletionHandler>();
        var tester = services.GetRequiredService<ICallTester>();
        var computed = await Computed.Capture(() => tester.Get(1));
        var method = typeof(ICallTester).GetMethod(nameof(ICallTester.Get))!;
        var call = ServiceCall.New(typeof(ICallTester), method, ArgumentList.New(1, CancellationToken.None));

        // act
        await handler.ApplyLocalInvalidations([call]);

        // assert
        call.ServiceType.Resolve().Should().Be(typeof(ICallTester));
        computed.IsConsistent().Should().BeFalse();
    }

    [Fact]
    public async Task InheritedMethodCapturedOnClientShouldBeAppliedOnServer()
    {
        // arrange
        await using var clientServices = CreateServices(s => s.AddFusion().AddClient<IDerivedCallTester>());
        await using var serverServices = CreateServices(
            s => s.AddFusion().AddService<IDerivedCallTester, DerivedCallTester>());
        var client = clientServices.GetRequiredService<IDerivedCallTester>();
        var tester = serverServices.GetRequiredService<IDerivedCallTester>();
        var computed = await Computed.Capture(() => tester.Get(1));
        var otherComputed = await Computed.Capture(() => tester.Get(2));
        var context = new DeferredInvalidationContext { Mode = DeferredInvalidationMode.Distributed };

        // act
        using (context.Activate())
            Invalidation.Defer(() => _ = client.Get(1));
        var calls = await context.CollectInvalidationCalls();
        await serverServices.GetRequiredService<FusionOperationCompletionHandler>().ApplyLocalInvalidations(calls);

        // assert
        calls.Should().HaveCount(1);
        computed.IsConsistent().Should().BeFalse();
        otherComputed.IsConsistent().Should().BeTrue();
    }
}
