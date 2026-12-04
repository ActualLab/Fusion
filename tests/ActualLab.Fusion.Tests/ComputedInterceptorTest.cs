using ActualLab.Fusion.Tests.Services;

namespace ActualLab.Fusion.Tests;

public class ComputedInterceptorTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        if (!isClient)
            fusion.AddService<ITimeService, TimeService>();
    }

    [Fact]
    public async Task AutoRecomputeTest()
    {
        // arrange
        var stateFactory = Services.StateFactory();
        var time = Services.GetRequiredService<ITimeService>();
        var c = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(1)));

        var count = 0L;
        using var state = stateFactory.NewComputed<DateTime>(
            FixedDelayer.YieldUnsafe,
            async ct => await c.Use(ct));
        state.Updated += (s, _)
            => Log?.LogInformation($"{++count} -> {s.Value:hh:mm:ss:fff}");

        // act + assert: updates
        await TestExt.When(
            () => count.Should().BeGreaterThan(2),
            TimeSpan.FromSeconds(5));

        // act + assert: no updates after the disposal
        var lastCount = count;
        state.Dispose();

        await Task.Delay(1000);
        count.Should().Be(lastCount);
    }

    [Fact]
    public async Task CancellationTest()
    {
        // arrange
        var time = Services.GetRequiredService<ITimeService>();

        // act + assert
        for (var i = 0; i < 5; i++) {
            await Task.Delay(300);
            var cts = new CancellationTokenSource();
            var task = time.GetTimeWithDelay(cts.Token);
            cts.Cancel();
            try {
                await task.ConfigureAwait(false);
                Assert.Fail("OperationCanceledException wasn't thrown.");
            }
            catch (OperationCanceledException) {
                // Intended
            }

            task = time.GetTimeWithDelay(default);
            await TestExt.When(
                () => task.IsCompletedSuccessfully.Should().BeTrue(),
                TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public async Task InvalidationAndCachingTest1()
    {
        // arrange
        var time = Services.GetRequiredService<ITimeService>();

        // act
        var c1 = await Computed.Capture(() => time.GetTime());

        // Wait for time invalidation
        await Task.Delay(500);

        // assert
        var c2a = await Computed.Capture(() => time.GetTime());
        c2a.Should().NotBeSameAs(c1);
        var c2b = await Computed.Capture(() => time.GetTime());
        c2b.Should().BeSameAs(c2a);
    }

    [Fact]
    public async Task InvalidationAndCachingTest2()
    {
        // TODO: Fix the test so that it starts right after the time invalidation,
        // otherwise it has a tiny chance of failure

        // arrange
        var time = Services.GetRequiredService<ITimeService>();

        // act + assert: capture
        var c1 = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(1)));
        c1.Should().NotBeNull();
        var c2 = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(2)));
        c2.Should().NotBeNull();
        c1.Should().NotBeSameAs(c2);

        var c1a = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(1)));
        var c2a = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(2)));
        c1.Should().BeSameAs(c1a);
        c2.Should().BeSameAs(c2a);

        // act + assert: capture after the invalidation
        // Wait for time invalidation
        await Task.Delay(500);

        c1a = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(1)));
        c2a = await Computed.Capture(() => time.GetTimeWithOffset(TimeSpan.FromSeconds(2)));
        c1.Should().NotBeSameAs(c1a);
        c2.Should().NotBeSameAs(c2a);
    }

    [Fact]
    public async Task InvalidationReturnsCompletedDefaultsForEveryAsyncShape()
    {
        // arrange
        var time = Services.GetRequiredService<ITimeService>();
        var taskComputed = await Computed.Capture(() => time.GetTime());
        var valueTaskComputed = await Computed.Capture(() => time.GetTimeAsValueTask());
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        // act + assert: invalidation calls
        using (Invalidation.Begin()) {
            var task = time.GetTime(cancellationSource.Token);
            task.IsCompletedSuccessfully.Should().BeTrue();
            task.Result.Should().Be(default);

            var valueTask = time.GetTimeAsValueTask(cancellationSource.Token);
            valueTask.IsCompletedSuccessfully.Should().BeTrue();
            valueTask.Result.Should().Be(default);
        }

        // assert: invalidation
        await taskComputed.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(1));
        await valueTaskComputed.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(1));
    }
}
