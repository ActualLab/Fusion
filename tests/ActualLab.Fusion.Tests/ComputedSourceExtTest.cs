namespace ActualLab.Fusion.Tests;

public class ComputedSourceExtTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task UpdateAndRecomputeShouldProduceNewValues()
    {
        // arrange
        var services = CreateServices();
        var counter = 0;
        var source = new ComputedSource<int>(services, -1,
            (_, _) => Task.FromResult(Interlocked.Increment(ref counter)));

        // act
        await source.Update();
        var updatedValue = source.Computed.Value;
        await source.Update();
        var valueAfterSecondUpdate = source.Computed.Value;
        await source.Recompute();
        var recomputedValue = source.Computed.Value;

        // assert
        updatedValue.Should().Be(1);
        valueAfterSecondUpdate.Should().Be(1);
        recomputedValue.Should().Be(2);
        source.Computed.IsConsistent().Should().BeTrue();
    }

    [Fact]
    public async Task InvalidateShouldMakeUseRecompute()
    {
        // arrange
        var services = CreateServices();
        var counter = 0;
        var source = new ComputedSource<int>(services, -1,
            (_, _) => Task.FromResult(Interlocked.Increment(ref counter)));
        await source.Use();

        // act
        source.Invalidate(immediately: true);
        var isConsistentAfterInvalidate = source.Computed.IsConsistent();
        var inconsistentValue = await source.Use(allowInconsistent: true);
        var valueAfterInvalidate = await source.Use();
        source.Invalidate(true, new InvalidationSource("test"));
        var valueAfterSourcedInvalidate = await source.Use(allowInconsistent: false);

        // assert
        isConsistentAfterInvalidate.Should().BeFalse();
        inconsistentValue.Should().Be(1);
        valueAfterInvalidate.Should().Be(2);
        valueAfterSourcedInvalidate.Should().Be(3);
    }
}
