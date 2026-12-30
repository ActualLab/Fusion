using System.Net.WebSockets;

namespace ActualLab.Rpc.WebSockets;

/// <summary>
/// Extension methods for <see cref="WebSocket"/> providing cross-platform send and receive overloads.
/// </summary>
public static class WebSocketExt
{
#if NETSTANDARD2_0
    public static ValueTask SendAsync(this WebSocket webSocket,
        ReadOnlyMemory<byte> buffer,
        WebSocketMessageType messageType,
        bool endOfMessage,
        CancellationToken cancellationToken)
    {
        var segment = new ArraySegment<byte>(buffer.ToArray());
        return webSocket.SendAsync(segment, messageType, endOfMessage, cancellationToken).ToValueTask();
    }
#endif

#if NETSTANDARD2_0
    public static Task<WebSocketReceiveResult> ReceiveAsync(this WebSocket webSocket,
        byte[] buffer, CancellationToken cancellationToken)
        => webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
#else
    public static ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(this WebSocket webSocket,
        byte[] buffer, CancellationToken cancellationToken)
        => webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
#endif

    // Never throws. The caller must dispose the socket: a close that timed out is still running.
    public static async Task CloseSilently(this WebSocket webSocket,
        WebSocketCloseStatus closeStatus, string description,
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        try {
            // A close abandoned on timeout fails once the socket is aborted, and nothing else awaits it
            var closeTask = webSocket.CloseAsync(closeStatus, description, cancellationToken);
            _ = closeTask.SuppressExceptions();
            await closeTask.WaitAsync(timeout, cancellationToken).SilentAwait(false);
        }
        catch {
            // Intended
        }
    }
}
