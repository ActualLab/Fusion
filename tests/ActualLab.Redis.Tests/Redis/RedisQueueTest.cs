using ActualLab.Redis;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Redis;

[RequiresRedis]
[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class RedisQueueTest(ITestOutputHelper @out) : RedisTestBase(@out)
{
    [SkipOnGitHubFact]
    public async Task BasicTest()
    {
        await using var queue = await CreateQueue<string>("q", true).ConfigureAwait(false);
        var sw = new Stopwatch();
        sw.Start();

        WriteLine($"{sw.ElapsedMilliseconds}: <- 1");
        await queue.Enqueue("1");
        WriteLine($"{sw.ElapsedMilliseconds}: -> {await queue.Dequeue()}");

        WriteLine($"{sw.ElapsedMilliseconds}: <- 2");
        await queue.Enqueue("2");
        WriteLine($"{sw.ElapsedMilliseconds}: -> {await queue.Dequeue()}");
    }

    // Dequeue used to ignore cancellation while the queue was empty: WaitResultAsync reports it as a
    // result rather than an exception, so the loop kept polling Redis until an item arrived
    [SkipOnGitHubFact, Regression]
    public async Task DequeueShouldStopOnCancellation()
    {
        // arrange
        await using var queue = await CreateQueue<string>($"empty-{Guid.NewGuid():N}").ConfigureAwait(false);
        using var cts = new CancellationTokenSource();
        var dequeueTask = queue.Dequeue(cts.Token);

        // act
        await Task.Delay(100);
        cts.Cancel();

        // assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => dequeueTask.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // A disposed queue's EnqueueSub hands out cancelled message tasks, so a pending Dequeue with
    // a token nobody cancels used to keep polling Redis forever
    [SkipOnGitHubFact, Regression]
    public async Task DequeueShouldStopWhenQueueIsDisposed()
    {
        // arrange
        var queue = await CreateQueue<string>($"empty-{Guid.NewGuid():N}").ConfigureAwait(false);
        var dequeueTask = queue.Dequeue();
        await Task.Delay(100);

        // act
        await queue.DisposeAsync();

        // assert
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => dequeueTask.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [SkipOnGitHubFact]
    [Stress]
    public async Task DistributionTest()
    {
        // The key prefix is per test, not per process, so a parallel run of this test would share "iq"
        var queueName = $"iq-{Guid.NewGuid():N}";
        await using var queue = await CreateQueue<int>(queueName, true).ConfigureAwait(false);

        var itemCount = 10_000;
        var writerCount = 4;
        var readerCount = 8;

        async Task Writer(int writerIndex) {
            await using var q = await CreateQueue<int>(queueName).ConfigureAwait(false);
            var rnd = new Random();
            for (var i = writerIndex; i < itemCount; i += writerCount) {
                await q.Enqueue(i).ConfigureAwait(false);
                var delay = rnd.Next(10);
                if (delay < 3)
                    await Task.Delay(delay);
            }
        }

        var writeTasks = Enumerable.Range(0, writerCount)
            .Select(i => Task.Run(() => Writer(i)))
            .ToArray();
        var writeTask = Task.WhenAll(writeTasks);

        // Readers stop by cancellation, never by abandoning a Dequeue call: an abandoned call
        // may already hold an item it popped, which is then lost
        using var stopReadersCts = new CancellationTokenSource();
        var stopReadersToken = stopReadersCts.Token;
        var readCount = 0;
        async Task<List<int>> Reader() {
            await using var q = await CreateQueue<int>(queueName).ConfigureAwait(false);
            var rnd = new Random();
            var list = new List<int>();
            try {
                while (true) {
                    var value = await q.Dequeue(stopReadersToken).ConfigureAwait(false);
                    list.Add(value);
                    if (Interlocked.Increment(ref readCount) == itemCount)
                        stopReadersCts.Cancel();
                    var delay = rnd.Next(10);
                    if (delay < 2)
                        await Task.Delay(delay);
                }
            }
            catch (OperationCanceledException) when (stopReadersToken.IsCancellationRequested) {
                // Every item is read
            }
            return list;
        }

        var sw = new Stopwatch();
        sw.Start();

        var readTasks = Enumerable.Range(0, readerCount)
            .Select(_ => Task.Run(Reader))
            .ToArray();
        var lists = await Task.WhenAll(readTasks).WaitAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        await writeTask.ConfigureAwait(false);
        WriteLine($"{sw.Elapsed}: completed");

        lists.Sum(x => x.Count).Should().Be(itemCount);
        var items = lists.SelectMany(i => i).ToImmutableHashSet();
        items.Count.Should().Be(itemCount);
    }

    private async Task<RedisQueue<T>> CreateQueue<T>(string id, bool reset = false)
    {
        var queue = GetRedisDb().GetQueue<T>(id, new() {
            EnqueueCheckPeriod = TimeSpan.FromSeconds(2),
        });
        if (reset)
            await queue.Remove().ConfigureAwait(false);
        return queue;
    }
}
