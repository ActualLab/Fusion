using ActualLab.Locking;

namespace ActualLab.Tests.Async;

public class ReentrantAsyncLockTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task CheckedPassTest()
    {
        // arrange
        var l = new AsyncLock(LockReentryMode.CheckedPass);

        // act
        var task1 = await Run().ConfigureAwait(false);

        // assert
        (await task1.ConfigureAwait(false)).Should().BeTrue();

        async Task<Task<bool>> Run() {
            using var r1 = await l.Lock().ConfigureAwait(false);
            r1.MarkLockedLocally();
            using var r2 = await l.Lock().ConfigureAwait(false);
            r2.MarkLockedLocally();
            (await Task.Run(async () => {
                using var r3 = await l.Lock().ConfigureAwait(false);
                r3.MarkLockedLocally();
                return true;
            })).Should().BeTrue();
            l.GetType()
                .GetProperty(nameof(l.IsLockedLocally))!
                .GetSetMethod(true)!
                .Invoke(l, [false]);
#pragma warning disable MA0100
            return Task.Run(async () => {
                using var r4 = await l.Lock().ConfigureAwait(false);
                r4.MarkLockedLocally();
                return true;
            });
#pragma warning restore MA0100
        }
    }

    [Fact]
    public async Task CheckedFailTest()
    {
        // arrange
        var l = new AsyncLock(LockReentryMode.CheckedFail);

        // act
        var task1 = await Run().ConfigureAwait(false);

        // assert
        (await task1.ConfigureAwait(false)).Should().BeTrue();

        async Task<Task<bool>> Run() {
            using var r1 = await l.Lock();
            r1.MarkLockedLocally();
            await Assert.ThrowsAsync<InvalidOperationException>(async () => {
                await l.Lock();
            });
            await Assert.ThrowsAsync<InvalidOperationException>(async () => {
                await Task.Run(async () => {
                    using var _ = await l.Lock().ConfigureAwait(false);
                    return true;
                });
            });
            l.GetType()
                .GetProperty(nameof(l.IsLockedLocally))!
                .GetSetMethod(true)!
                .Invoke(l, [false]);
#pragma warning disable MA0100
            return Task.Run(async () => {
                using var r2 = await l.Lock().ConfigureAwait(false);
                r2.MarkLockedLocally();
                return true;
            });
#pragma warning restore MA0100
        }
    }
}
