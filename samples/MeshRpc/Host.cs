using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.Mesh;
using ActualLab.Fusion.Rpc;
using ActualLab.Fusion.Server;
using ActualLab.Fusion.Server.Rpc;
using ActualLab.Rpc;
using ActualLab.Rpc.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Pastel;
using Samples.MeshRpc.Services;
using static Samples.MeshRpc.HostFactorySettings;

namespace Samples.MeshRpc;

public sealed class Host : WorkerBase
{
    // CacheFallbackDelay: rerouting should always beat it, so a served cached value means rerouting
    // was too slow - which is what TestRunner's staleness check is there to catch. The framework
    // default is zero, i.e. serve the cached value the moment the peer drops.
    private static readonly RpcCallTimeouts OutboundCallTimeouts = new(double.PositiveInfinity, 60) {
        CacheFallbackDelay = TimeSpan.FromSeconds(1),
    };
    private static readonly IRemoteComputedCache SharedRemoteComputedCache;
    private static int _lastId;

    public string Id { get; }
    public MeshNode Node { get; }
    public int PortSlot { get; }
    public RpcServiceMode ServiceMode { get; }
    public bool UseRemoteComputedCache { get; }
    public string Url { get; }
    public WebApplication App { get; }
    public IServiceProvider Services => App.Services;

    public static string GetUrl(int portSlot)
        => $"http://localhost:{22222 + portSlot}/";

    static Host()
    {
        var sharedServices = new ServiceCollection()
            .AddFusion()
            .AddSharedRemoteComputedCache<InMemoryRemoteComputedCache, InMemoryRemoteComputedCache.Options>(
                _ => InMemoryRemoteComputedCache.Options.Default)
            .Services
            .BuildServiceProvider();
        SharedRemoteComputedCache = sharedServices.GetRequiredService<IRemoteComputedCache>();
    }

    public Host(int portSlot)
    {
        ServiceMode = portSlot < 0
            ? RpcServiceMode.Client
            : RpcServiceMode.Distributed;
        UseRemoteComputedCache = ServiceMode == RpcServiceMode.Client
            || UseRemoteComputedCacheSampler.Next();

        var id = $"{ServiceMode:G}{(UseRemoteComputedCache ? "+Cache" : "")}-{Interlocked.Increment(ref _lastId)}";
        if (portSlot >= 0)
            id = $"{id}:{portSlot}";
        Id = id;
        PortSlot = portSlot;
        Url = GetUrl(portSlot);
        Node = ServiceMode == RpcServiceMode.Distributed
            ? new MeshNode(Id, Url, MeshSettings.CounterRole)
            : new MeshNode(Id, Url);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders().AddDebug();

        var services = builder.Services;

        // Fusion, RPC & mesh setup. Mesh refs are backend refs, so the backend RPC endpoint is exposed.
        var fusion = services.AddFusion();
        fusion.AddWebServer(exposeBackend: true);
        fusion.AddMesh(Node, _ => ServiceMode == RpcServiceMode.Distributed
            ? MeshOptions.Default with { DefaultShardScheme = MeshRegistry.CounterShards }
            : MeshOptions.Default
                .WithService<ISimpleCounter>(MeshRegistry.CounterShards)
                .WithService<IFusionCounter>(MeshRegistry.CounterShards));
        services.AddSingleton<MeshMembership>(_ => new SharedMeshMembership(Node));
        fusion.AddMeshWebSocketClient();
        services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = MeshRouter.RouterFactory,
            TimeoutsProvider = static _ => OutboundCallTimeouts,
        });
        if (UseRemoteComputedCache)
            services.AddSingleton(SharedRemoteComputedCache);

        // Actual services
        services.AddSingleton(_ => this);
        fusion.Rpc.AddService<ISimpleCounter, SimpleCounter>(ServiceMode);
        fusion.Commander.AddHandlers<ISimpleCounter>();
        fusion.AddService<IFusionCounter, FusionCounter>(ServiceMode);
        services.AddHostedService<MeshStateUpdater>();
        services.AddHostedService<LifetimeController>();
        services.AddHostedService<TestRunner>();
        var app = builder.Build();

        app.UseWebSockets();
        app.MapRpcWebSocketServer();
        App = app;
    }

    public override string ToString()
        => Id;

    public void RequestStop()
    {
        try {
            Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        }
        catch (ObjectDisposedException) {
            // Already stopping
        }
    }

    protected override async Task OnRun(CancellationToken cancellationToken)
    {
        try {
            var runTask = App.RunAsync(Url).WaitAsync(cancellationToken);
            await runTask.WaitAsync(cancellationToken).SilentAwait(false);
            if (!runTask.IsCompleted) { // cancellationToken is cancelled
                RequestStop();
                await runTask.ConfigureAwait(false);
            }
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested) {
            await Console.Error.WriteLineAsync(
                $"{this} failed: {e.GetType().Name}({e.Message}), {e.StackTrace}".PastelBg(ConsoleColor.DarkRed));
        }
        finally {
            MeshRegistry.Unregister(this);
        }
    }
}
