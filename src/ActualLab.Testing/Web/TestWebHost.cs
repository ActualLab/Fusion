using System.Net.Sockets;
using Microsoft.Extensions.Hosting;
using ActualLab.IO;
#if NETCOREAPP
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
#else
using Owin;
using System.Net;
using System.Net.Http;
using System.Web.Http;
#endif

namespace ActualLab.Testing.Web;

/// <summary>
/// Defines the contract for a test web host that manages
/// an <see cref="IHost"/>, server, and HTTP client creation.
/// </summary>
public interface ITestWebHost : IDisposable
{
    public IHost Host { get; }
    public IServiceProvider Services { get; }
    public IServer Server { get; }
    public ILoggerFactory LoggerFactory { get; }
    public Uri ServerUri { get; }

    public Task<IAsyncDisposable> Serve(bool disposeOnStop = true);
    public HttpClient CreateClient();
}

/// <summary>
/// Abstract base class for test web hosts providing Kestrel (or OWIN) server setup,
/// host lifecycle management, and HTTP client creation.
/// </summary>
public abstract class TestWebHostBase : ITestWebHost
{
    private const int MaxBindRetryCount = 3;

    private bool _hasStarted;

    protected Lazy<IHost> HostLazy { get; set; }

    public IHost Host => HostLazy.Value;
    public IServiceProvider Services => Host.Services;
    public IServer Server => Services.GetRequiredService<IServer>();
    public ILoggerFactory LoggerFactory => Services.GetRequiredService<ILoggerFactory>();
    // Changes only if the first Serve() call finds the port taken; restarts keep it
    public Uri ServerUri { get; private set; }

    protected TestWebHostBase(bool useHttps = false)
    {
        var localPort = WebTestHelpers.GetUnusedTcpPort();
        ServerUri = WebTestHelpers.GetLocalUri(localPort, useHttps ? "https" : "http");
        HostLazy = new Lazy<IHost>(CreateHost);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing) return;

        if (HostLazy.IsValueCreated)
            Host.Dispose();
    }

    public async Task<IAsyncDisposable> Serve(bool disposeOnStop = true)
    {
        await StartHost().ConfigureAwait(false);
        var addresses = Server.Features.Get<IServerAddressesFeature>();
        var serverUri = addresses?.Addresses?.FirstOrDefault();
        var log = LoggerFactory.CreateLogger(GetType());
        log.LogInformation("Serving @ {Uri}", serverUri);

        // ReSharper disable once HeapView.BoxingAllocation
        return AsyncDisposable.New(async self => {
            var host1 = self.Host;
            // Graceful shutdown is capped by HostOptions.ShutdownTimeout, see CreateHostBuilder
            await host1.StopAsync().SilentAwait(false);
            if (disposeOnStop) {
                if (host1 is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else
                    host1.Dispose();
            }
            self.HostLazy = new Lazy<IHost>(CreateHost);
        }, this);
    }

    public virtual HttpClient CreateClient()
        => new() { BaseAddress = ServerUri };

    protected virtual IHost CreateHost()
        => CreateHostBuilder().Build();

    protected virtual IHostBuilder CreateHostBuilder()
    {
        var wwwRootDir = FilePath.GetApplicationTempDirectory() & "tmp_wwwroot";
        Directory.CreateDirectory(wwwRootDir);

        var builder = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder();
        builder.UseDefaultServiceProvider((ctx, options) => {
            options.ValidateScopes = true;
            options.ValidateOnBuild = true;
        });
        builder.ConfigureServices(services => {
            services.AddSingleton<TestServiceProviderTag>();
            // Tiny: test teardown always has open WebSockets, which never close
            // gracefully, so Kestrel drains them for the full period on every stop
            services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromMilliseconds(50));
        });

#if NETCOREAPP
        builder.ConfigureWebHost(webHost => {
            webHost.UseKestrel(kestrel => {
                kestrel.ConfigureEndpointDefaults(listen => {
                    listen.Protocols = WebHostProtocols;
                    if (Equals(ServerUri.Scheme, "https"))
                        listen.UseHttps(ServerCertificateLazy.Value);
                });
            });
        webHost.UseSockets(socket => socket.NoDelay = true);
            webHost.UseKestrel();
            webHost.UseUrls(ServerUri.ToString());
            webHost.UseContentRoot(wwwRootDir);
            ConfigureWebHost(webHost);
        });
#endif

#if NETFRAMEWORK
        builder.ConfigureServices(
            (_, services) => {
                services.Configure<OwinWebApiServerOptions>(c => {
                    c.Urls = ServerUri.ToString();
                    c.ConfigureBuilder = ConfigureAppBuilder;
                    c.ConfigureHttp = ConfigureHttp;
                });
                services.AddHostedService<GenericWebHostService>();
                services.AddSingleton<IServer, OwinWebApiServer>();
            }
        );
#endif

        ConfigureHost(builder);
        return builder;
    }

    protected virtual void ConfigureHost(IHostBuilder builder) { }

    // Private methods

    private async Task StartHost()
    {
        for (var retryCount = 0;; retryCount++) {
            var host = Host;
            try {
                await host.StartAsync().ConfigureAwait(false);
                _hasStarted = true;
                return;
            }
            catch (Exception e) when (!_hasStarted && retryCount < MaxBindRetryCount && IsAddressInUse(e)) {
                // Another process took the port between its allocation and this bind
                await host.StopAsync().SilentAwait(false);
                if (host is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().SilentAwait(false);
                else
                    host.Dispose();
                ServerUri = WebTestHelpers.GetLocalUri(WebTestHelpers.GetUnusedTcpPort(), ServerUri.Scheme);
                HostLazy = new Lazy<IHost>(CreateHost);
            }
        }
    }

    private static bool IsAddressInUse(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException) {
            if (e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
                return true;
#if NETFRAMEWORK
            // HttpListener: ERROR_SHARING_VIOLATION or ERROR_ALREADY_EXISTS
            if (e is HttpListenerException { ErrorCode: 32 or 183 })
                return true;
#endif
            if (e is AggregateException { InnerExceptions.Count: > 1 } ae)
                return ae.InnerExceptions.Any(IsAddressInUse);
        }

        return false;
    }

#if NETCOREAPP
    protected virtual HttpProtocols WebHostProtocols => HttpProtocols.Http1AndHttp2;

    protected virtual void ConfigureWebHost(IWebHostBuilder webHost) { }

    // A self-signed certificate is used instead of the ASP.NET dev certificate, so HTTPS test
    // hosts work without 'dotnet dev-certs https' being set up (e.g. in CI / containers).
    private static readonly Lazy<X509Certificate2> ServerCertificateLazy = new(CreateServerCertificate);

    private static X509Certificate2 CreateServerCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(sanBuilder.Build());
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));

        // Re-importing via PFX makes the private key usable by Kestrel on every OS.
        var pfx = certificate.Export(X509ContentType.Pfx);
#if NET9_0_OR_GREATER
        return X509CertificateLoader.LoadPkcs12(pfx, null);
#else
        return new X509Certificate2(pfx);
#endif
    }
#endif

#if NETFRAMEWORK
    protected virtual void ConfigureHttp(IServiceProvider services, HttpConfiguration config) { }

    protected virtual void ConfigureAppBuilder(IServiceProvider services, IAppBuilder builder) { }
#endif
}
