using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ActualLab.Testing.Web;

/// <summary>
/// Utility methods for web-related test setup, including finding unused TCP ports
/// and creating local URIs.
/// </summary>
public static class WebTestHelpers
{
    // Below the dynamic (ephemeral) port ranges of Linux (32768+), Windows and macOS (49152+),
    // so an outbound client socket can't take an allocated port before the test host binds it
    private const int PortBandStart = 15000;
    private const int PortBandSize = 17000;

    // Parallel test processes start from different points of the band
    private static int _lastPortIndex = GetInitialPortIndex();

    public static Uri GetLocalUri(int port, string protocol = "http")
        => new($"{protocol}://127.0.0.1:{port}");

    public static Uri GetUnusedLocalUri(string protocol = "http")
        => GetLocalUri(GetUnusedTcpPort(), protocol);

    public static int GetUnusedTcpPort()
    {
        for (var i = 0; i < PortBandSize; i++) {
            var index = Interlocked.Increment(ref _lastPortIndex);
            var port = PortBandStart + (int)((uint)index % PortBandSize);
            if (CanBindTcpPort(port))
                return port;
        }
        throw new InvalidOperationException("Can't find an unused TCP port.");
    }

    // Private methods

    private static int GetInitialPortIndex()
    {
        using var process = Process.GetCurrentProcess();
        return (int)((uint)process.Id * 7919u % PortBandSize);
    }

    private static bool CanBindTcpPort(int port)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        try {
            listener.Start();
            return true;
        }
        catch (SocketException) {
            return false;
        }
        finally {
            listener.Stop();
        }
    }
}
