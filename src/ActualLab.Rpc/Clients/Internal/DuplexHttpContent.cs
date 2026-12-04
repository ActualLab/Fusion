using System.Net;
using System.Net.Http.Headers;

namespace ActualLab.Rpc.Clients.Internal;

/// <summary>
/// An <see cref="HttpContent"/> that hands its request body <see cref="Stream"/> to the caller and keeps
/// the request open until <see cref="Complete"/> is called, which enables full-duplex HTTP/2 exchange.
/// </summary>
public sealed class DuplexHttpContent : HttpContent
{
    private readonly TaskCompletionSource<Stream> _whenStreamReady = TaskCompletionSourceExt.New<Stream>();
    private readonly TaskCompletionSource _whenCompleted = TaskCompletionSourceExt.New();

    public Task<Stream> WhenStreamReady => _whenStreamReady.Task;

    public DuplexHttpContent()
        => Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

    public void Complete()
        => _whenCompleted.TrySetResult();

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => SerializeToStream(stream, CancellationToken.None);

#if NET5_0_OR_GREATER
    protected override Task SerializeToStreamAsync(
        Stream stream, TransportContext? context, CancellationToken cancellationToken)
        => SerializeToStream(stream, cancellationToken);
#endif

    protected override bool TryComputeLength(out long length)
    {
        length = -1;
        return false;
    }

    // Private methods

    private async Task SerializeToStream(Stream stream, CancellationToken cancellationToken)
    {
        try {
            // SocketsHttpHandler doesn't flush HTTP/2 request headers when the request has content,
            // so without this flush they may never leave the client until the body is written
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) {
            // The response may still arrive, and whoever awaits WhenStreamReady then must not hang
            _whenStreamReady.TrySetException(e);
            throw;
        }
        _whenStreamReady.TrySetResult(stream);
        await _whenCompleted.Task.ConfigureAwait(false);
    }
}
