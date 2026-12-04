using ActualLab.Concurrency;

namespace ActualLab.Tests.Concurrency;

public class DedicatedThreadSchedulerTest
{
    [Fact]
    public async Task TasksShouldRunOnDedicatedThread()
    {
        // arrange
        using var stopCts = new CancellationTokenSource();
        var scheduler = new DedicatedThreadScheduler(stopToken: stopCts.Token);
        var taskFactory = new TaskFactory(scheduler);

        // act
        var isBackground = scheduler.Thread.IsBackground;
        var threads = await Task.WhenAll(
            Enumerable.Range(0, 3).Select(_ => taskFactory.StartNew(() => Thread.CurrentThread)));
        stopCts.Cancel();
        var isStopped = scheduler.Thread.Join(TimeSpan.FromSeconds(5));

        // assert
        threads.Should().OnlyContain(t => t == scheduler.Thread);
        isBackground.Should().BeTrue();
        scheduler.MaximumConcurrencyLevel.Should().Be(1);
        isStopped.Should().BeTrue();
    }

    [Fact]
    public async Task TasksShouldRunInQueueOrder()
    {
        // arrange
        using var stopCts = new CancellationTokenSource();
        var scheduler = new DedicatedThreadScheduler(stopToken: stopCts.Token);
        var taskFactory = new TaskFactory(scheduler);
        var order = new List<int>();

        // act
        var tasks = Enumerable.Range(0, 10).Select(i => taskFactory.StartNew(() => order.Add(i))).ToArray();
        await Task.WhenAll(tasks);
        stopCts.Cancel();

        // assert
        order.Should().Equal(Enumerable.Range(0, 10));
    }
}
