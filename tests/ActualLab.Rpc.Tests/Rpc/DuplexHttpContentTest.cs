#if NET5_0_OR_GREATER
using ActualLab.Rpc.Clients.Internal;

namespace ActualLab.Tests.Rpc;

public class DuplexHttpContentTest(ITestOutputHelper @out) : TestBase(@out)
{
    // RpcHttpClient awaits WhenStreamReady after the response arrives, so a failed header flush
    // must fail it rather than leave it pending forever
    [Fact, Regression]
    public async Task FailedFlushShouldFailWhenStreamReady()
    {
        // arrange
        using var content = new DuplexHttpContent();

        // act
        var copyTask = content.CopyToAsync(new FailingFlushStream());

        // assert
        await Assert.ThrowsAnyAsync<Exception>(() => copyTask.WaitAsync(TimeSpan.FromSeconds(10)));
        await Assert.ThrowsAsync<IOException>(() => content.WhenStreamReady.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // Nested types

    private sealed class FailingFlushStream : MemoryStream
    {
        public override void Flush()
            => throw new IOException("Flush failed.");

        public override Task FlushAsync(CancellationToken cancellationToken)
            => Task.FromException(new IOException("Flush failed."));
    }
}
#endif
