using ActualLab.Fusion.Tests.Services;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests;

public class FusionTestHostTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task ClientComputedShouldBeInvalidatedByServerIncrement()
    {
        // arrange
        await using var host = await this.NewFusionHost(h => h.AddComputeService<ICounterService, CounterService>());
        var counters = host.Client<ICounterService>();
        var computed = await Computed.Capture(() => counters.Get("a"));

        // act
        await counters.Increment("a");

        // assert
        await computed.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(5));
        (await counters.Get("a")).Should().Be(1);
    }

    [Fact]
    public async Task DbFeatureShouldCreateTheDb()
    {
        // arrange
        var options = new FusionTestHostOptions { Features = FusionTestFeatures.Operations };
        await using var host = await this.NewFusionHost(options: options);

        // act
        await using var dbContext = await host.CreateDbContext();

        // assert
        (await dbContext.Database.CanConnectAsync()).Should().BeTrue();
    }
}
