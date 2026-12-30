using ActualLab.DependencyInjection;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// Verifies that <see cref="RpcInboundContext.Current"/> is the context of the call that owns the running code,
/// even if this code runs inside a system call handler: $sys.Cancel invokes cancellation callbacks synchronously.
/// </summary>
[Regression]
public sealed class RpcInboundContextTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(RpcTestTransport.InMemory)]
    [InlineData(RpcTestTransport.Loopback)]
    [InlineData(RpcTestTransport.WebSocket)]
    public async Task CancellationCallbackShouldSeeItsOwnCall(RpcTestTransport transport)
    {
        // arrange
        var probe = new Probe();
        await using var host = await NewRpcHost(
            h => h.AddService<ITester, Tester>(withCommands: false).Configure(s => s.AddSingleton(probe)),
            new RpcTestHostOptions { Transport = transport });
        var client = host.ClientServices.RpcHub().GetClient<ITester>();

        // act
        await StartAndCancel(client, probe);
        var methodName = await probe.WhenCancelled.Task.WaitAsync(Timeout);

        // assert
        methodName.Should().Be(nameof(ITester.Wait));
    }

    [Fact]
    public async Task CallProcessedInsideSystemCallHandlerShouldSeeItsOwnContext()
    {
        // The call is processed inline only if the backend already waits for a message, so it may take a few tries
        for (var i = 0; i < 20; i++) {
            // act
            var (methodName, isInsideCallback) = await CallBackendFromCancellationCallback();

            // assert
            methodName.Should().Be(nameof(ITester.GetCallInfo));
            if (isInsideCallback)
                return;
        }
        Assert.Fail("The call was never processed inside $sys.Cancel handler.");
    }

    // Private methods

    private static async Task<(string MethodName, bool IsInsideCallback)> CallBackendFromCancellationCallback()
    {
        var network = new RpcTestNetwork(); // Its channels run continuations synchronously
        var probe = new Probe();
        await using var backend = NewNetworkHost(network, "backend", "backend", s => s
            .AddSingleton(probe)
            .AddRpc().AddServer<ITester, Tester>());
        await using var frontend = NewNetworkHost(network, "frontend", "backend", s => s
            .AddSingleton(probe)
            .AddRpc().AddServerAndClient<ITester, Tester>());
        await using var clientServices = NewNetworkHost(network, "client", "frontend", s => s
            .AddRpc().AddClient<ITester>());
        var client = clientServices.RpcHub().GetClient<ITester>();
        var backendClient = frontend.RpcHub().GetClient<ITester>();
        await backendClient.GetCallInfo().WaitAsync(Timeout); // Connects
        probe.OnCancelled = () => backendClient.GetCallInfo();

        await StartAndCancel(client, probe);
        await probe.WhenCancelled.Task.WaitAsync(Timeout);
        return await probe.OnCancelledTask!.WaitAsync(Timeout);
    }

    private static async Task StartAndCancel(ITester client, Probe probe)
    {
        using var cts = new CancellationTokenSource();
        var waitTask = client.Wait(cts.Token);
        await probe.WhenStarted.Task.WaitAsync(Timeout);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waitTask.WaitAsync(Timeout));
    }

    private static ServiceProvider NewNetworkHost(
        RpcTestNetwork network, string host, string targetHost, Action<IServiceCollection> configure)
    {
        var targetRef = RpcRef.NewClient(targetHost);
        var services = new ServiceCollection();
        services.AddSingleton<TestServiceProviderTag>();
        var rpc = services.AddRpc();
        rpc.AddTestNetworkClient(network, _ => RpcTestNetworkClientOptions.Default with { HostName = host });
        services.AddSingleton(_ => RpcOutboundCallOptions.Default with { RouterFactory = _ => _ => targetRef });
        configure.Invoke(services);
        var c = services.BuildServiceProvider();
        network.AddHost(host, c.RpcHub());
        return c;
    }

    // Nested types

    public interface ITester : IRpcService
    {
        public Task Wait(CancellationToken cancellationToken = default);
        public Task<(string MethodName, bool IsInsideCallback)> GetCallInfo(
            CancellationToken cancellationToken = default);
    }

    public class Tester(Probe probe) : ITester
    {
        [ThreadStatic]
        private static bool _isInsideCallback;

        public virtual async Task Wait(CancellationToken cancellationToken = default)
        {
            var whenDone = TaskCompletionSourceExt.New<Unit>();
            using var registration = cancellationToken.Register(() => {
                _isInsideCallback = true;
                try {
                    probe.OnCancelledTask = probe.OnCancelled?.Invoke();
                    probe.WhenCancelled.TrySetResult(GetCurrentMethodName());
                }
                finally {
                    _isInsideCallback = false;
                    whenDone.TrySetResult(default);
                }
            });
            probe.WhenStarted.TrySetResult(default);
            await whenDone.Task.ConfigureAwait(false);
        }

        public virtual Task<(string MethodName, bool IsInsideCallback)> GetCallInfo(
            CancellationToken cancellationToken = default)
            => Task.FromResult((GetCurrentMethodName(), _isInsideCallback));

        private static string GetCurrentMethodName()
            => RpcInboundContext.GetCurrent().Call.MethodDef.MethodInfo.Name;
    }

    public sealed class Probe
    {
        public TaskCompletionSource<Unit> WhenStarted { get; } = TaskCompletionSourceExt.New<Unit>();
        public TaskCompletionSource<string> WhenCancelled { get; } = TaskCompletionSourceExt.New<string>();
        public Func<Task<(string, bool)>>? OnCancelled { get; set; }
        public Task<(string, bool)>? OnCancelledTask { get; set; }
    }
}
