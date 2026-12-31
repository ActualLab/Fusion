using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.LogProcessing;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Tests.CommandR.Services;

namespace ActualLab.Fusion.Tests;

[Regression]
public class DbLogWatcherDisposalTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisposeShouldDisposeShardWatchers(bool mustRun)
    {
        // arrange
        await using var services = CreateServices();
        var watcher = new TestLogWatcher(services);
        if (mustRun)
            _ = watcher.Run();
        await watcher.NotifyChanged("a");

        // act
        await watcher.DisposeAsync();

        // assert
        watcher.Created["a"].IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task DisposedWatcherShouldNotCreateShardWatchers()
    {
        // arrange
        await using var services = CreateServices();
        var watcher = new TestLogWatcher(services);
        await watcher.DisposeAsync();

        // act
        await watcher.NotifyChanged("a");
        var whenChanged = async () => await watcher.WhenChanged("a").WaitAsync(Timeout);

        // assert
        await whenChanged.Should().ThrowAsync<OperationCanceledException>();
        watcher.Created.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShardWatcherCreatedDuringDisposalShouldBeDisposed(bool mustNotify)
    {
        // arrange
        await using var services = CreateServices();
        var whenCreating = TaskCompletionSourceExt.New<Unit>();
        var allowCreation = TaskCompletionSourceExt.New<Unit>();
        var watcher = new TestLogWatcher(services) {
            OnCreate = _ => {
                whenCreating.TrySetResult(default);
                allowCreation.Task.Wait(Timeout);
            },
        };
        var callTask = Task.Run(() => mustNotify ? watcher.NotifyChanged("a") : watcher.WhenChanged("a"));
        await whenCreating.Task.WaitAsync(Timeout);

        // act
        var disposeTask = Task.Run(() => watcher.DisposeAsync().AsTask());
        var isDisposedFirst = await Task.WhenAny(disposeTask, Task.Delay(Timeout.DivideBy(2))) == disposeTask;
        allowCreation.TrySetResult(default);
        await disposeTask.WaitAsync(Timeout);
        var call = async () => await callTask.WaitAsync(Timeout);

        // assert
        isDisposedFirst.Should().BeTrue("disposal must not wait for the creation");
        if (mustNotify)
            await call.Should().NotThrowAsync();
        else
            await call.Should().ThrowAsync<OperationCanceledException>();
        await TestExt.When(() => watcher.Created["a"].IsDisposed.Should().BeTrue(), Timeout);
        watcher.Created["a"].NotifyCount.Should().Be(0);
    }

    [Fact]
    public async Task FailedShardWatcherShouldNotPreventDisposalOfOthers()
    {
        // arrange
        await using var services = CreateServices();
        var watcher = new TestLogWatcher(services) {
            OnCreate = shard => {
                if (shard == "bad")
                    throw new InvalidOperationException("Test.");
            },
        };
        await watcher.NotifyChanged("a");
        var notifyBad = async () => await watcher.NotifyChanged("bad");
        await notifyBad.Should().ThrowAsync<InvalidOperationException>();

        // act
        await watcher.DisposeAsync();

        // assert
        watcher.Created["a"].IsDisposed.Should().BeTrue();
    }

    // Private methods

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddFusion();
        services.AddDbContextServices<TestDbContext>();
        return services.BuildServiceProvider();
    }

    // Nested types

    private sealed class TestLogWatcher(IServiceProvider services)
        : DbLogWatcher<TestDbContext, DbOperation>(services)
    {
        public ConcurrentDictionary<string, TestShardWatcher> Created { get; } = new(StringComparer.Ordinal);
        public Action<string>? OnCreate { get; init; }

        protected override DbShardWatcher CreateShardWatcher(string shard)
        {
            OnCreate?.Invoke(shard);
            return Created[shard] = new TestShardWatcher(shard);
        }
    }

    private sealed class TestShardWatcher(string shard) : DbShardWatcher(shard)
    {
        public int NotifyCount { get; private set; }

        public override Task NotifyChanged(CancellationToken cancellationToken)
        {
            NotifyCount++;
            return Task.CompletedTask;
        }
    }
}
