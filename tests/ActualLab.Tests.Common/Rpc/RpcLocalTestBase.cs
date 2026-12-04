using ActualLab.DependencyInjection;
using ActualLab.Rpc;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// An adapter over InMemory <see cref="RpcTestHost"/>s: every <see cref="CreateServices"/> call builds a new host
/// and returns its container, which the test owns (as before the hosts existed, nothing else references it).
/// </summary>
public abstract class RpcLocalTestBase(ITestOutputHelper @out) : TestBase(@out)
{
    protected string WireFormat { get; set; } = RpcTestBase.DefaultWireFormat;
    protected bool UseLogging { get; set; } = true;
    protected bool UseDebugLog { get; set; } = true;

    // Protected methods

    protected virtual ServiceProvider CreateServices(
        Action<IServiceCollection>? configureServices = null)
    {
        var host = CreateHost(new RpcTestHostOptions {
            Transport = RpcTestTransport.InMemory,
            WireFormat = WireFormat,
            Log = TestLogOptions.Default with { IsEnabled = UseLogging, UseDebugLog = UseDebugLog },
        });
        host.Configure(services => {
            ConfigureServices((ServiceCollection)services);
            configureServices?.Invoke(services);
        });
        var c = (ServiceProvider)host.ServerServices;
        StartServices(c);
        return c;
    }

    protected virtual RpcTestHost CreateHost(RpcTestHostOptions options)
        => new(Out, options);

    protected virtual void StartServices(IServiceProvider services)
        => RpcTestHost.ConnectInMemory(services);

    // RpcTestHost has already added the logging, RpcTestClient and wire format services when this is called
    protected virtual void ConfigureServices(ServiceCollection services)
    { }

    protected Task ConnectionDisruptor(
        string workerId, RpcTestConnection connection, CancellationToken cancellationToken)
        => ConnectionDisruptor(workerId, connection, null, null, cancellationToken);

    protected async Task ConnectionDisruptor(
        string workerId,
        RpcTestConnection connection,
        Func<Random, int>? connectedTime,
        Func<Random, int>? disconnectedTime,
        CancellationToken cancellationToken)
    {
        // ReSharper disable once LocalFunctionHidesMethod
        void WriteLine(string message)
            => Out.WriteLine($"ConnectionDisruptor #{workerId}: {message}");

        WriteLine("started");
        connectedTime ??= rnd => rnd.Next(50, 150);
        disconnectedTime ??= rnd => rnd.Next(10, 40);
        try {
            var rnd = new Random();
            while (true) {
                await Task.Delay(connectedTime.Invoke(rnd), cancellationToken).ConfigureAwait(false);
                // WriteLine("disconnecting");
                await connection.Disconnect(cancellationToken).ConfigureAwait(false);

                await Task.Delay(disconnectedTime.Invoke(rnd), cancellationToken).ConfigureAwait(false);
                // WriteLine("connecting");
                await connection.Connect(cancellationToken).ConfigureAwait(false);
            }
        }
        catch {
            // Intended
        }
        WriteLine("stopping");
        var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try {
            await connection.Connect(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) {
            WriteLine("couldn't complete Connect in time");
        }
        finally {
            timeoutCts.CancelAndDisposeSilently();
        }
        await Delay(0.2).ConfigureAwait(false); // Just in case
        WriteLine("stopped");
    }
}
