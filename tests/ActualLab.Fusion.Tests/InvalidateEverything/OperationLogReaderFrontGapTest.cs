using ActualLab.Fusion.Tests.Services;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests.InvalidateEverything;

[Regression, Collection(nameof(InvalidateEverythingTests))]
public class OperationLogReaderFrontGapTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        if (!isClient)
            services.AddFusion().AddService<CounterService>();
    }

    [Fact]
    public async Task ResolveFrontGapTest()
    {
        var reader = new GapTestLogReader(new(), Services);
        var counters = Services.GetRequiredService<CounterService>();
        await counters.Set("frontGap", 1);
        var computed = await Computed.Capture(() => counters.Get("frontGap"));
        computed.IsConsistent().Should().BeTrue();

        var dbContext = await CreateDbContext();
        await using var _ = dbContext;
        dbContext.Operations.Add(OperationLogReaderGapTest.NewDbOperation(10));
        dbContext.Operations.Add(OperationLogReaderGapTest.NewDbOperation(100));
        await dbContext.SaveChangesAsync();

        // Normal gap: entries below the cursor survive -> no sweep
        var nextIndex = await reader.RunResolveFrontGap(dbContext, 50, 100);
        nextIndex.Should().Be(50);
        computed.IsConsistent().Should().BeTrue();

        // Coverage loss: no entries below the cursor -> pessimistic full sweep
        nextIndex = await reader.RunResolveFrontGap(dbContext, 5, 10);
        nextIndex.Should().Be(10);
        reader.GetNextIndex().Should().Be(10);
        computed.IsConsistent().Should().BeFalse();
    }
}
