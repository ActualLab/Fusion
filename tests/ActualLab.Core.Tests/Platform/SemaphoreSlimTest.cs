using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Platform;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class SemaphoreSlimTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact(Timeout = 5000)]
    public async Task WaitTest1()
    {
        // arrange
        var s = new SemaphoreSlim(0);
        _ = Task.Run(async () => {
            await Task.Delay(TimeSpan.FromSeconds(1));
            s.Release();
        });

        // act
        var timestamp = CpuTimestamp.Now;
        WriteLine(timestamp.Elapsed.ToShortString());
        await s.WaitAsync();
        var elapsed = timestamp.Elapsed;
        WriteLine(elapsed.ToShortString());

        // assert
        elapsed.TotalSeconds.Should().BeGreaterThan(0.9);
    }

    [Fact(Timeout = 5000)]
    public async Task WaitTest2()
    {
        // arrange
        var s = new SemaphoreSlim(0);
        s.CurrentCount.Should().Be(0);
        s.Release();

        // act
        var timestamp = CpuTimestamp.Now;
        WriteLine(timestamp.Elapsed.ToShortString());
        await s.WaitAsync();
        var elapsed = timestamp.Elapsed;
        WriteLine(elapsed.ToShortString());

        // assert
        elapsed.TotalSeconds.Should().BeLessThan(0.5);
    }
}
