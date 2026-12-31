using ActualLab.RestEase;
using ActualLab.Rpc;
using ActualLab.Rpc.Clients;
using ActualLab.Rpc.Testing;
using ActualLab.Tests.Rpc;
using ActualLab.Time.Testing;
#if NET5_0_OR_GREATER
using System.Net.Security;
#endif

namespace ActualLab.Tests;

/// <summary>
/// Owns the containers of an RPC test: one for the single-container transports, or a server and a client one
/// for WebSocket and Http. <see cref="RpcTestHostOptions.Transport"/> picks the transport.
/// </summary>
public class RpcTestHost(ITestOutputHelper @out, RpcTestHostOptions? options = null) : IAsyncDisposable
{
    private readonly List<Action<IServiceCollection, bool>> _configureActions = [];
    private ServiceProvider? _serverServices;
    private ServiceProvider? _clientServices;
    private IAsyncDisposable? _serveHandle;
    private bool _areHostedServicesStarted;
    private int _isDisposed;

    public ITestOutputHelper Out { get; } = @out;
    // Read whenever a container is built and whenever a lazily created RPC service of it is resolved,
    // so a change affects only the containers and services created after it
    public RpcTestHostOptions Options { get; set; } = options ?? new();
    public RpcTestTransport Transport => Options.Transport;
    // False when the ConfigureServices actions call AddDefaultServices themselves (see RpcTestBase)
    public bool MustAddDefaultServices { get; init; } = true;

    public bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;
    // Both throw after DisposeAsync: e.g. a leaked client's URL resolver must not rebuild the server
    public IServiceProvider ServerServices => IsDisposed
        ? throw Errors.Disposed()
        : _serverServices ??= NewServices(isClient: false);
    public IServiceProvider ClientServices => Options.IsSingleContainer
        ? ServerServices
        : IsDisposed
            ? throw Errors.Disposed()
            : _clientServices ??= NewServices(isClient: true);

    // The ASP.NET Core / OWIN host of every transport except InMemory.
    // Its container is a copy of the ServerServices registrations, so its singletons are separate instances.
    public RpcWebHost WebHost => Options.Transport is RpcTestTransport.InMemory
        ? throw Errors.NoWebHost(Options.Transport)
        : ServerServices.GetRequiredService<RpcWebHost>();
    public Uri ServerUri => Options.Transport is RpcTestTransport.WebSocket or RpcTestTransport.Http
        ? WebHost.ServerUri
        : throw Errors.NoServerUri(Options.Transport);
    public RpcTestConnection Connection => Options.Transport is RpcTestTransport.InMemory
        ? ServerServices.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend)
        : throw Errors.NoConnection(Options.Transport);
    public RpcPeer ClientPeer => GetClientPeer(isBackend: false);
    public RpcPeer BackendClientPeer => GetClientPeer(isBackend: true);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
            return;

        var clientServices = Interlocked.Exchange(ref _clientServices, null);
        var serveHandle = Interlocked.Exchange(ref _serveHandle, null);
        var services = Interlocked.Exchange(ref _serverServices, null);
        // Every step runs even if an earlier one throws
        List<Exception>? errors = null;
        if (clientServices is not null)
            await RunStep(() => clientServices.DisposeAsync()).ConfigureAwait(false);
        if (serveHandle is not null)
            await RunStep(() => serveHandle.DisposeAsync()).ConfigureAwait(false);
        if (services is not null) {
            if (_areHostedServicesStarted) {
                try {
                    await services.HostedServices().Stop().ConfigureAwait(false);
                }
                catch {
                    // Intended: a failed stop mustn't fail the test
                }
            }
            await RunStep(() => services.DisposeAsync()).ConfigureAwait(false);
        }
        if (errors is not null)
            throw errors.Count == 1 ? errors[0] : new AggregateException(errors);

        return;

        async Task RunStep(Func<ValueTask> step) {
            try {
                await step.Invoke().ConfigureAwait(false);
            }
            catch (Exception e) {
                (errors ??= []).Add(e);
            }
        }
    }

    // Registration

    public RpcTestHost Configure(Action<IServiceCollection> configure)
        => ConfigureServices((services, _) => configure.Invoke(services));

    public RpcTestHost ConfigureServer(Action<IServiceCollection> configure)
        => ConfigureServices((services, isClient) => {
            if (!isClient)
                configure.Invoke(services);
        });

    // Client-only actions run only in the client container of the WebSocket and Http transports
    public RpcTestHost ConfigureClient(Action<IServiceCollection> configure)
        => ConfigureServices((services, isClient) => {
            if (isClient)
                configure.Invoke(services);
        });

    // The bool argument is isClient; it's always false for the single-container transports
    public RpcTestHost ConfigureServices(Action<IServiceCollection, bool> configure)
    {
        if (_serverServices is not null)
            throw Errors.AlreadyBuilt();

        _configureActions.Add(configure);
        return this;
    }

    // Registers TImpl as the server of TService and TService as its client, the way the transport needs it
    public RpcTestHost AddService<TService, TImpl>(bool withCommands = true)
        where TService : class, IRpcService
        where TImpl : class, TService
        => ConfigureServices((services, isClient) => {
            var rpc = services.AddRpc();
            var commander = services.AddCommander();
            switch (Options.Transport) {
            case RpcTestTransport.InMemory or RpcTestTransport.Loopback:
                rpc.AddServerAndClient<TService, TImpl>();
                if (withCommands)
                    commander.AddHandlers<TImpl>();
                break;
            case RpcTestTransport.Local:
                rpc.AddDistributedService<TService, TImpl>();
                if (withCommands)
                    commander.AddHandlers<TImpl>();
                break;
            default:
                if (isClient) {
                    rpc.AddClient<TService>();
                    if (withCommands)
                        commander.AddService(typeof(TService));
                }
                else {
                    rpc.AddServer<TService, TImpl>();
                    if (withCommands)
                        commander.AddService(typeof(TImpl));
                }
                break;
            }
        });

    // Lifetime

    public virtual async Task Start(CancellationToken cancellationToken = default)
    {
        await StartHostedServices(cancellationToken).ConfigureAwait(false);
        switch (Options.Transport) {
        case RpcTestTransport.InMemory:
            ConnectInMemory(ServerServices);
            break;
        case RpcTestTransport.WebSocket or RpcTestTransport.Http:
            _serveHandle ??= await WebHost.Serve().ConfigureAwait(false);
            break;
        }
    }

    public async Task StartHostedServices(CancellationToken cancellationToken = default)
    {
        var services = ServerServices;
        _areHostedServicesStarted = true;
        await services.HostedServices().Start(cancellationToken).ConfigureAwait(false);
    }

    // Disposes the client container (WebSocket and Http only); the next ClientServices call builds a new one
    public async Task NewClient()
    {
        var clientServices = Interlocked.Exchange(ref _clientServices, null);
        if (clientServices is not null)
            await clientServices.DisposeAsync().ConfigureAwait(false);
    }

    public T Client<T>()
        where T : class
        => ClientServices.GetRequiredService<T>();

    public async Task AssertNoCalls()
    {
        var hub = ClientServices.RpcHub();
        foreach (var isBackend in (bool[])[false, true]) {
            var peer = TryGetClientPeer(hub, isBackend);
            if (peer is not null)
                await TestHelpers.AssertNoCalls(peer, Out).ConfigureAwait(false);
        }
    }

    // Configures and starts the host, or disposes it when that fails
    public static async Task<THost> StartNew<THost>(
        THost host,
        Action<THost>? configure = null,
        CancellationToken cancellationToken = default)
        where THost : RpcTestHost
    {
        try {
            configure?.Invoke(host);
            await host.Start(cancellationToken).ConfigureAwait(false);
            return host;
        }
        catch {
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public virtual void AddDefaultServices(IServiceCollection services, bool isClient)
    {
        services.AddSingleton<TestServiceProviderTag>();
        if (Options.UseTestClock)
            services.AddSingleton(_ => new MomentClockSet(new TestClock()));
        services.AddSingleton(Out);
        services.AddTestLogging(Out, Options.Log);
        if (Options.Transport is RpcTestTransport.InMemory)
            AddInMemoryTransport(services);
        else
            AddWebTransport(services, isClient);
    }

    // Builds a container that isn't tracked by the host: the caller owns it
    public ServiceProvider NewServices(bool isClient)
    {
        // The default format is random, so it's necessary to reproduce a failure
        Out.WriteLine($"RPC wire format: {Options.WireFormat} (default: {RpcTestFormats.Default})");
        var services = new ServiceCollection();
        if (MustAddDefaultServices)
            AddDefaultServices(services, isClient);
        foreach (var configure in _configureActions)
            configure.Invoke(services, isClient);
        return services.BuildServiceProvider();
    }

    // Connects the default frontend and backend RpcTestClient connections of an InMemory container
    public static void ConnectInMemory(IServiceProvider services)
    {
        var testClient = services.GetRequiredService<RpcTestClient>();
        _ = testClient.CreateDefaultConnection(isBackend: false).Connect();
        _ = testClient.CreateDefaultConnection(isBackend: true).Connect();
    }

    // Private methods

    private void AddInMemoryTransport(IServiceCollection services)
    {
        var rpc = services.AddRpc();
        rpc.AddTestClient();
        services.AddSingleton<RpcOutboundCallOptions>(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = methodDef => methodDef.IsBackend
                ? static _ => RpcRef.DefaultBackend
                : static _ => RpcRef.Default,
        });
        services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
            UseRandomHandshakeIndex = true,
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcServerPeer(hub, route)
                : new RpcClientPeer(hub, route),
        });
        rpc.ConfigureWireFormats(f => {
            f.Add([.. Options.WireFormats]);
            f.DefaultFormat = f[Options.WireFormat];
        });
    }

    private void AddWebTransport(IServiceCollection services, bool isClient)
    {
        var rpc = services.AddRpc();
#if NET5_0_OR_GREATER
        var useHttp = Options.Transport is RpcTestTransport.Http;
        if (useHttp)
            rpc.AddHttpClient(_ => WebHost.ServerUri.ToString());
        else
            rpc.AddWebSocketClient(_ => WebHost.ServerUri.ToString());
#else
        rpc.AddWebSocketClient(_ => WebHost.ServerUri.ToString());
#endif
        services.AddSingleton<RpcOutboundCallOptions>(_ => {
            var connectionKind = Options.ConnectionKind;
            return RpcOutboundCallOptions.Default with {
                RouterFactory = methodDef => _ => RpcRef.GetDefaultRef(connectionKind, methodDef.IsBackend),
            };
        });
        // Ignores RpcConfiguration.WireFormats: tests that need other formats register their own resolver
        services.AddSingleton(_ => {
            var formats = new RpcWireFormatConfiguration();
            formats.Add([.. Options.WireFormats]);
            formats.DefaultFormat = formats[Options.WireFormat];
            formats.BackendOnlyFormatKeys = Options.BackendOnlyFormatKeys;
            return new RpcWireFormatResolver(formats);
        });
#if NET5_0_OR_GREATER
        if (useHttp)
            services.AddSingleton<RpcHttpClientOptions>(_ => new RpcHttpClientOptions() {
                HostUrlResolver = _ => WebHost.ServerUri.ToString(),
                FrameDelayerFactory = Options.FrameDelayerFactory,
                // The test host uses a self-signed certificate, so the client must skip TLS validation
                HttpClientFactory = _ => new HttpClient(new SocketsHttpHandler {
                    SslOptions = new SslClientAuthenticationOptions {
                        RemoteCertificateValidationCallback = (_, _, _, _) => true,
                    },
                }),
            });
        else
#endif
            services.AddSingleton<RpcWebSocketClientOptions>(_ => new RpcWebSocketClientOptions() {
                HostUrlResolver = _ => WebHost.ServerUri.ToString(),
                FrameDelayerFactory = Options.FrameDelayerFactory,
            });

        if (!isClient) {
            services.AddSingleton(_ => {
                var options = Options;
                var useHttpClient = options.Transport is RpcTestTransport.Http;
                return new RpcWebHost(services, options.ControllerAssembly, useHttpClient, options.UseHttps) {
                    ExposeBackend = options.ExposeBackend,
                    RequireReconnectProof = options.RequireReconnectProof,
                };
            });
        }
        else {
            var restEase = services.AddRestEase();
            restEase.ConfigureHttpClient((_, _, httpClientOptions) => {
                var apiUri = new Uri($"{WebHost.ServerUri}api/");
                httpClientOptions.HttpClientActions.Add(c => c.BaseAddress = apiUri);
            });
        }
    }

    private RpcPeer GetClientPeer(bool isBackend)
    {
        var hub = ClientServices.RpcHub();
        return Options.Transport is RpcTestTransport.InMemory
            ? hub.Services.GetRequiredService<RpcTestClient>().GetConnection(x => x.IsBackend == isBackend).ClientPeer
            : hub.GetClientPeer(RpcRef.GetDefaultRef(Options.ConnectionKind, isBackend));
    }

    private RpcPeer? TryGetClientPeer(RpcHub hub, bool isBackend)
    {
        if (Options.Transport is not RpcTestTransport.InMemory)
            return hub.TryGetPeer(RpcRef.GetDefaultRef(Options.ConnectionKind, isBackend), out var peer) ? peer : null;

        var connection = hub.Services.GetRequiredService<RpcTestClient>().Connections.Values
            .FirstOrDefault(x => x.ClientPeerRef.IsBackend == isBackend);
        return connection?.ClientPeer;
    }

    // Nested types

    private static class Errors
    {
        public static Exception NoWebHost(RpcTestTransport transport)
            => new InvalidOperationException($"The {transport} transport has no web host.");
        public static Exception NoServerUri(RpcTestTransport transport)
            => new InvalidOperationException($"The {transport} transport has no server URI.");
        public static Exception NoConnection(RpcTestTransport transport)
            => new InvalidOperationException(
                $"The {transport} transport has no RpcTestConnection: it exists only for the InMemory one.");
        public static Exception Disposed()
            => new ObjectDisposedException(nameof(RpcTestHost));
        public static Exception AlreadyBuilt()
            => new InvalidOperationException("The host's containers are already built.");
    }
}
