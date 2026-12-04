using ActualLab.Diagnostics;
using ActualLab.Fusion.Diagnostics;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Tests.Diagnostics;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class FusionMonitorTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task MonitorShouldReportAccessesAndRegistrationsOfOneCollectPeriod()
    {
        // arrange
        var services = CreateServicesWithComputeService<FusionMonitorProbeService>();
        var probeService = services.GetRequiredService<FusionMonitorProbeService>();
        var accessesSource = TaskCompletionSourceExt.New<(int Hits, int Misses)>();
        var registrationsSource = TaskCompletionSourceExt.New<(int Adds, int Removes)>();
        await using var monitor = new FusionMonitor(services) {
            CollectPeriod = TimeSpan.FromMilliseconds(50),
            AccessSampler = Sampler.Always,
            RegistrationSampler = Sampler.Always,
            AccessFilter = static c => IsProbeCategory(c.Input.Category),
            AccessStatisticsPreprocessor = statistics => {
                foreach (var (category, counts) in statistics)
                    if (IsProbeCategory(category) && counts is { Item1: > 0, Item2: > 0 })
                        accessesSource.TrySetResult(counts);
            },
            RegistrationStatisticsPreprocessor = statistics => {
                foreach (var (category, counts) in statistics)
                    if (IsProbeCategory(category) && counts is { Item1: > 0, Item2: > 0 })
                        registrationsSource.TrySetResult(counts);
            },
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        // act
        monitor.Start();
        var key = 0;
        while (!(accessesSource.Task.IsCompleted && registrationsSource.Task.IsCompleted)) {
            key++;
            await probeService.Get(key);
            await probeService.Get(key);
            using (Invalidation.Begin())
                _ = probeService.Get(key);
            await Task.Delay(10, cts.Token);
        }
        await monitor.DisposeAsync();

        // assert
        var (hits, misses) = await accessesSource.Task;
        var (adds, removes) = await registrationsSource.Task;
        hits.Should().BeGreaterThan(0);
        misses.Should().BeGreaterThan(0);
        adds.Should().BeGreaterThan(0);
        removes.Should().BeGreaterThan(0);
        monitor.WhenRunning!.IsCompleted.Should().BeTrue();
    }

    // Private methods

    private static bool IsProbeCategory(string category)
        => category.Contains(nameof(FusionMonitorProbeService), StringComparison.Ordinal);

    // Nested types

    public class FusionMonitorProbeService : IComputeService
    {
        [ComputeMethod]
        public virtual Task<int> Get(int key)
            => Task.FromResult(key);
    }
}
