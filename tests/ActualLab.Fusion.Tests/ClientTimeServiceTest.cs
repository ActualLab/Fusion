using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ClientTimeServiceTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        var rpc = fusion.Rpc;
        if (!isClient) {
            fusion.AddService<ITimeService, TimeService>();
            // Just to trigger invocation of a few methods:
            rpc.Configure<ITimeService>().Remove();
            rpc.Configure<ITimeServer>().IsServer(typeof(TimeService)).HasName(nameof(ITimeService));
        }
        else
            fusion.AddClient<ITimeService>();
    }

    [Fact]
    public async Task Test1()
    {
        // arrange
        var epsilon = GetEpsilon();

        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var client = ClientServices.GetRequiredService<ITimeService>();

        // act + assert: the current time
        var cTime = await Computed.Capture(() => client.GetTime());

        cTime.Options.AutoInvalidationDelay.Should().Be(ComputedOptions.Default.AutoInvalidationDelay);
        if (!cTime.IsConsistent()) {
            cTime = await cTime.Update();
            cTime.IsConsistent().Should().BeTrue();
        }
        (DateTime.Now - cTime.Value).Should().BeLessThan(epsilon);

        // act + assert: auto-invalidation
        await TestExt.When(
            () => cTime.IsConsistent().Should().BeFalse(),
            TimeSpan.FromSeconds(5));
        var time = await cTime.Use();
        (DateTime.Now - time).Should().BeLessThan(epsilon);
    }

    [Fact]
    public async Task Test2()
    {
        // arrange
        var epsilon = GetEpsilon();
        if (TestRunnerInfo.IsBuildAgent())
            epsilon = epsilon.MultiplyBy(2);

        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<ITimeService>();

        // act + assert
        for (int i = 0; i < 20; i++) {
            var time = await service.GetTime();
            (DateTime.Now - time).Should().BeLessThan(epsilon);
            time = await service.GetTimeAsValueTask();
            (DateTime.Now - time).Should().BeLessThan(epsilon);
            await Task.Delay(TimeSpan.FromSeconds(0.1));
        }
    }

    [Fact]
    public async Task TestInvalidation()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<ITimeService>();

        // act + assert
        using (Invalidation.Begin()) {
            var time = await service.GetTime();
            time.Should().Be(default);
            time = await service.GetTimeAsValueTask();
            time.Should().Be(default);
        }
    }

    [Fact]
    public async Task TestFormattedTime()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<ITimeService>();

        // act + assert: special formats
        (await service.GetFormattedTime("")).Should().Be("");
        (await service.GetFormattedTime("null")).Should().Be(null);

        // act + assert: a time format
        var format = "{0:s}";
        var matchCount = 0;
        for (int i = 0; i < 20; i++) {
            var time = await service.GetTime();
            var formatted = await service.GetFormattedTime(format);
            // ReSharper disable once HeapView.BoxingAllocation
            var expected = string.Format(format, time);
            if (formatted == expected)
                matchCount++;
            await Task.Delay(TimeSpan.FromSeconds(0.1));
        }
        matchCount.Should().BeGreaterThan(2);
    }

    [Fact]
    public async Task TestNoMethod()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<ITimeService>();

        // act + assert
        await Assert.ThrowsAsync<RpcException>(async () => {
            await service.GetTimeNoMethod();
        });
    }

    // Private methods

    private TimeSpan GetEpsilon()
    {
#if NETCOREAPP
        var epsilon = TimeSpan.FromSeconds(0.5);
#else
        var epsilon = TimeSpan.FromSeconds(0.7);
#endif
        return epsilon;
    }
}
