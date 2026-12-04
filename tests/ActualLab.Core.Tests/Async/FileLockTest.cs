using ActualLab.IO;
using ActualLab.Locking;

namespace ActualLab.Tests.Async;

public class FileLockTest
{
    [Fact]
    public async Task LockShouldCreateFileAndExcludeSecondLocker()
    {
        // arrange
        var path = NewTempPath();
        try {
            var fileLock = new FileLock(path, []);
            var otherLock = new FileLock(path, []);

            // act
            var releaser = await fileLock.Lock();
            var otherLockError = await Record.ExceptionAsync(() => otherLock.Lock().AsTask());
            releaser.Dispose();
            using var otherReleaser = await otherLock.Lock();

            // assert
            File.Exists(path).Should().BeTrue();
            otherLockError.Should().BeAssignableTo<IOException>();
            fileLock.Path.Should().Be(path);
            fileLock.ReentryMode.Should().Be(LockReentryMode.Unchecked);
        }
        finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LockShouldRetryAndFailWhenRetryIntervalsAreExhausted()
    {
        // arrange
        var path = NewTempPath();
        try {
            using var releaser = await FileLock.Lock(path);
            var yieldedIntervalCount = 0;

            // act
            var error = await Record.ExceptionAsync(() => FileLock.Lock(path, RetryIntervals()).AsTask());

            // assert
            error.Should().BeAssignableTo<IOException>();
            yieldedIntervalCount.Should().Be(2, "every retry interval must be used before the lock gives up");
            return;

            IEnumerable<TimeSpan> RetryIntervals() {
                for (var i = 0; i < 2; i++) {
                    yieldedIntervalCount++;
                    yield return TimeSpan.FromMilliseconds(1);
                }
            }
        }
        finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task LockShouldWorkThroughAsyncLockInterface()
    {
        // arrange
        var path = NewTempPath();
        try {
            using var fileLock = new FileLock(path, []);
            using var otherFileLock = new FileLock(path, []);
            IAsyncLock asyncLock = fileLock;
            IAsyncLock otherAsyncLock = otherFileLock;

            // act
            var releaser = await asyncLock.Lock(CancellationToken.None);
            releaser.MarkLockedLocally();
            var otherLockError = await Record.ExceptionAsync(
                () => otherAsyncLock.Lock(CancellationToken.None).AsTask());
            releaser.Dispose();
            var otherReleaser = await otherAsyncLock.Lock(CancellationToken.None);
            otherReleaser.Dispose();

            // assert
            otherLockError.Should().BeAssignableTo<IOException>();
            otherReleaser.Should().NotBeNull();
            new FileLock(path).RetryIntervals.Should().BeSameAs(FileLock.DefaultRetryIntervals);
        }
        finally {
            File.Delete(path);
        }
    }

    private static FilePath NewTempPath()
        => FilePath.GetTempPath() & $"fusion-file-lock-{Guid.NewGuid():N}.lock";
}
