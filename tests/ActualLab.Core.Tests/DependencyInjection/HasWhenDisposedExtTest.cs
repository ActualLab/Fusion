namespace ActualLab.Tests.DependencyInjection;

public class HasWhenDisposedExtTest
{
    [Fact]
    public void ThrowIfDisposedOrDisposingShouldThrowOnceDisposalStarts()
    {
        // arrange
        var target = new TestTarget();

        // act
        target.ThrowIfDisposedOrDisposing();
        target.WhenDisposed = TaskCompletionSourceExt.New<Unit>().Task;
        var error = Assert.Throws<ObjectDisposedException>(target.ThrowIfDisposedOrDisposing);

        // assert
        error.ObjectName.Should().Contain(nameof(TestTarget));
    }

    // Nested types

    private sealed class TestTarget : IHasWhenDisposed
    {
        public Task? WhenDisposed { get; set; }
        public bool IsDisposed => WhenDisposed?.IsCompleted ?? false;
    }
}
