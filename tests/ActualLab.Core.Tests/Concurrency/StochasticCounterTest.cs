using ActualLab.Concurrency;
using ActualLab.OS;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Concurrency;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class StochasticCounterTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void BasicTest()
    {
        // arrange
        var c = new StochasticCounter();

        // assert: initial state
        c.Precision.Should().Be(0);
        c.Value.Should().Be(0);

        // act + assert: increment
        c.TryIncrement(1).Should().BeTrue();
        c.Value.Should().Be(0);
        c.TryIncrement(1).Should().BeTrue();
        c.Value.Should().Be(0);

        // act + assert: decrement
        c.TryDecrement(-1).Should().BeTrue();
        c.Value.Should().Be(0);
        c.TryDecrement(0).Should().BeFalse("the value is already at min");
        c.Value.Should().Be(0);
    }

    [Fact]
    public async Task ConcurrentTest()
    {
        // arrange
        var c = new StochasticCounter(StochasticCounter.DefaultPrecision);
        c.Precision.Should().Be(HardwareInfo.ProcessorCountPo2);
        c.Value.Should().Be(0);

        const int iterationCount = 1_000_000;
        const int runCount = 5;
        var agentCount = HardwareInfo.GetProcessorCountFraction(2);
        var incrementCount = (double)(agentCount * iterationCount);
        WriteLine($"Increment count: {incrementCount}");
        for (var i = 0; i < runCount; i++) {
            // act
            c.Reset();
            var startedAt = CpuTimestamp.Now;
            var tasks = Enumerable.Range(0, agentCount)
                .Select(_ => Task.Run(() => {
                    var min = 0;
                    var max = 0;
                    var actualIncrementCount = 0;
                    var actualDecrementCount = 0;
                    for (var j = 0; j < iterationCount; j++) {
                        if (c.Increment() is { } max1) {
                            actualIncrementCount++;
                            max = Math.Max(max, max1);
                        }

                        if (c.Decrement() is { } min1) {
                            actualDecrementCount++;
                            min = Math.Min(min, min1);
                        }
                        if (j % 250_000 == 0)
                            WriteLine($"- {j}: ({min}, {max}), counts: ({actualIncrementCount}, {actualDecrementCount})");
                    }
                    return (min, max);
                }))
                .ToArray();
            var results = await Task.WhenAll(tasks);
            var duration = (CpuTimestamp.Now - startedAt).TotalSeconds;
            var ops = (incrementCount * 2) / duration;

            // assert
            var min = results.Min(x => x.min);
            var max = results.Min(x => x.max);
            var value = c.Value;
            var deviation = Math.Max(Math.Max(max, -min), Math.Abs(value));
            var pDeviation = deviation / incrementCount;

            WriteLine($"{i}: {pDeviation:P2} ({deviation}) -> {ops/1000_000:N1}M ops/s");
            pDeviation.Should().BeInRange(-0.01, 0.05);
        }
    }

    [Theory]
    [InlineData(1, 3, 3)]
    [InlineData(8, 16, 16)]
    [InlineData(8, 10, 16)]
    public void TryIncrementShouldStopAtMax(int precision, int max, int expectedValue)
    {
        // arrange
        const int sampled = 0;
        const int unsampled = 1;
        var c = new StochasticCounter(precision);

        // act
        while (c.TryIncrement(sampled, max))
            c.Value.Should().BeLessThanOrEqualTo(expectedValue);

        // assert
        c.Value.Should().Be(expectedValue);
        c.TryIncrement(unsampled, max).Should().BeFalse();
        c.Value.Should().Be(expectedValue);
    }

    [Theory]
    [InlineData(1, -3, -3)]
    [InlineData(8, -16, -16)]
    [InlineData(8, -10, -16)]
    public void TryDecrementShouldStopAtMin(int precision, int min, int expectedValue)
    {
        // arrange
        const int sampled = 0;
        const int unsampled = 1;
        var c = new StochasticCounter(precision);

        // act
        while (c.TryDecrement(sampled, min))
            c.Value.Should().BeGreaterThanOrEqualTo(expectedValue);

        // assert
        c.Value.Should().Be(expectedValue);
        c.TryDecrement(unsampled, min).Should().BeFalse();
        c.Value.Should().Be(expectedValue);
    }
}
