using ActualLab.Diagnostics;
using ActualLab.Locking;
using ActualLab.Rpc;
using ActualLab.Tests.Rpc;

namespace ActualLab.Tests;

/// <summary>
/// An adapter over a WebSocket / Http / Loopback / Local <see cref="RpcTestHost"/> for the test classes
/// that configure their containers through the <see cref="ConfigureServices"/> hook.
/// </summary>
public abstract class RpcTestBase(ITestOutputHelper @out) : TestBase(@out)
{
    public static string DefaultWireFormat => RpcTestFormats.Default;

    private static readonly AsyncLock InitializeLock = new(LockReentryMode.CheckedFail);
    protected static readonly RpcRef ClientPeerRef = RpcRef.Default;
    protected static readonly RpcRef BackendClientPeerRef = RpcRef.DefaultBackend;

    private RpcTestHost? _host;
    private bool _isDisposed;
    private RpcTestHostOptions _hostOptions = new() {
        Transport = RpcTestTransport.WebSocket,
        Log = TestLogOptions.Default with { Categories = TestLog.RpcCategories },
    };

    // The options of the host, which is created on the first Host / Services access;
    // later changes apply to the containers built after them (see RpcTestHost.Options)
    protected RpcTestHostOptions HostOptions {
        get => _host?.Options ?? _hostOptions;
        set {
            _hostOptions = value;
            if (_host is not null)
                _host.Options = value;
        }
    }

    protected RpcPeerConnectionKind ConnectionKind {
        get => HostOptions.ConnectionKind;
        init => HostOptions = HostOptions with { Transport = ToTransport(value, UseHttpClient) };
    }
    protected Func<RpcFrameDelayer?>? RpcFrameDelayerFactory {
        get => HostOptions.FrameDelayerFactory;
        set => HostOptions = HostOptions with { FrameDelayerFactory = value };
    }
    protected string WireFormat {
        get => HostOptions.WireFormat;
        set => HostOptions = HostOptions with { WireFormat = value };
    }
    // The test suite runs the whole format matrix - including the Newtonsoft ones - over real
    // sockets, so test servers opt back into client-selected Newtonsoft formats
    protected ImmutableHashSet<string> BackendOnlyFormatKeys {
        get => HostOptions.BackendOnlyFormatKeys;
        set => HostOptions = HostOptions with { BackendOnlyFormatKeys = value };
    }
    protected bool ExposeBackend {
        get => HostOptions.ExposeBackend;
        init => HostOptions = HostOptions with { ExposeBackend = value };
    }
    protected bool RequireReconnectProof {
        get => HostOptions.RequireReconnectProof;
        init => HostOptions = HostOptions with { RequireReconnectProof = value };
    }
    protected bool UseHttpClient {
        get => HostOptions.Transport is RpcTestTransport.Http;
        init => HostOptions = HostOptions with { Transport = ToTransport(ConnectionKind, value) };
    }
    protected bool UseHttps {
        get => HostOptions.UseHttps;
        init => HostOptions = HostOptions with { UseHttps = value };
    }
    protected bool UseTestClock {
        get => HostOptions.UseTestClock;
        init => HostOptions = HostOptions with { UseTestClock = value };
    }
    protected bool UseLogging {
        get => HostOptions.Log.IsEnabled;
        init => HostOptions = HostOptions with { Log = HostOptions.Log with { IsEnabled = value } };
    }
    protected bool UseDebugLog {
        get => HostOptions.Log.UseDebugLog;
        set => HostOptions = HostOptions with { Log = HostOptions.Log with { UseDebugLog = value } };
    }
    protected bool IsLogEnabled { get; init; } = true;

    // Only Reset() re-creates the host once the test is disposed
    public RpcTestHost Host => _isDisposed
        ? throw new ObjectDisposedException(GetType().Name)
        : _host ??= CreateHost();
    public IServiceProvider Services => Host.ServerServices;
    public IServiceProvider ClientServices => Host.ClientServices;
    public IServiceProvider WebServices => WebHost.Services;

    public RpcWebHost WebHost => Host.WebHost;
    public ILogger? Log => (field ??= Services.LogFor(GetType())).IfEnabled(LogLevel.Debug, IsLogEnabled);

    public override async Task InitializeAsync()
    {
        using var releaser = await InitializeLock.Lock().ConfigureAwait(false);
        releaser.MarkLockedLocally();
        await Host.StartHostedServices();
    }

    public override async Task DisposeAsync()
    {
        _isDisposed = true;
        var host = _host;
        if (host is not null)
            await host.DisposeAsync();
    }

    // Reset helpers - useful for running multiple tests with fresh client state

    public async Task Reset()
    {
        await DisposeAsync().ConfigureAwait(false);
        _host = null;
        _isDisposed = false;
        await InitializeAsync().ConfigureAwait(false);
    }

    public Task ResetClientServices()
        => _host?.NewClient() ?? Task.CompletedTask;

    // Protected methods

    protected virtual RpcTestHost CreateHost()
    {
        var host = new RpcTestHost(Out, _hostOptions with { ControllerAssembly = GetType().Assembly }) {
            MustAddDefaultServices = false,
        };
        return host.ConfigureServices((services, isClient) => {
            ConfigureServices(services, isClient);
            ConfigureTestServices(services, isClient);
        });
    }

    // Builds an extra container the test owns, e.g. a second client
    protected IServiceProvider CreateServices(bool isClient = false)
        => Host.NewServices(isClient);

    protected virtual void ConfigureTestServices(IServiceCollection services, bool isClient)
    { }

    // Adds the host's logging, transport and wire format services; overrides call it first
    protected virtual void ConfigureServices(IServiceCollection services, bool isClient)
        => Host.AddDefaultServices(services, isClient);

    // Private methods

    private static RpcTestTransport ToTransport(RpcPeerConnectionKind connectionKind, bool useHttpClient)
        => connectionKind switch {
            RpcPeerConnectionKind.Loopback => RpcTestTransport.Loopback,
            RpcPeerConnectionKind.Local => RpcTestTransport.Local,
            _ => useHttpClient ? RpcTestTransport.Http : RpcTestTransport.WebSocket,
        };
}
