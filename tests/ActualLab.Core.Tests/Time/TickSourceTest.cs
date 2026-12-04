using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Time;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class TickSourceTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static double ToleranceMultiplier => TestRunnerInfo.IsBuildAgent() ? 5 : 1;

    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var delays = new[] { 1, 10, 15, 16, 30 }.Select(x => TimeSpan.FromMilliseconds(x)).ToArray();
        var maxShrinkage = TimeSpan.FromMilliseconds(3 * ToleranceMultiplier);

        // act + assert
        foreach (var delay in delays) {
            WriteLine("");
            WriteLine($"Delay: {delay.ToShortString()}");
            var tickSource = new TickSource(delay);
            var now = CpuTimestamp.Now;
            var lastNow = now;
            var minElapsed = TimeSpan.FromSeconds(10);
            for (var i = 0; i < 50; i++) {
                await tickSource.WhenNextTick();
                var elapsed = lastNow.Elapsed;
                elapsed.Should().BeGreaterThanOrEqualTo(delay - maxShrinkage);
                if (i < 5)
                    WriteLine($"- {elapsed.TotalMilliseconds:F3}ms");
                if (i > 1)
                    minElapsed = TimeSpanExt.Min(minElapsed, elapsed);
                lastNow = CpuTimestamp.Now;
            }
            WriteLine($"Min. elapsed: {minElapsed.TotalMilliseconds:F3}ms");
        }
    }

    [Fact]
    public async Task ThreadPoolContinuationTest()
    {
        // arrange
        var tickSource = new TickSource(TimeSpan.FromMilliseconds(10));

        // act
        var threadIds = (await Enumerable.Range(0, 10_000)
            .Select(async _ => {
                await tickSource.WhenNextTick().ConfigureAwait(false);
                return Environment.CurrentManagedThreadId;
            })
            .Collect()
            ).Distinct()
            .ToList();

        // assert
        WriteLine($"ThreadIDs: {threadIds.ToDelimitedString()}");
        threadIds.Count.Should().BeGreaterThan(1);
    }
}
