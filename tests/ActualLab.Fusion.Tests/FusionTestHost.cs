using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ActualLab.IO;
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Client.Caching;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Fusion.EntityFramework.Npgsql;
using ActualLab.Fusion.EntityFramework.Redis;
using ActualLab.Fusion.Extensions;
using ActualLab.Fusion.Server;
#if !NETFRAMEWORK
using ActualLab.Fusion.Server.Rpc;
#endif
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Fusion.Tests.Extensions;
using ActualLab.Locking;
using ActualLab.Rpc;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests;

[Flags]
public enum FusionTestFeatures
{
    None = 0,
    Db = 1,
    Operations = 2 | Db,
    Auth = 4,
    KeyValueStore = 8,
    // A client-side cache, so All doesn't include it
    RemoteComputedCache = 16,
    All = Db | Operations | Auth | KeyValueStore,
}

public enum OperationLogWatcherKind
{
    // Npgsql on PostgreSql, FileSystem otherwise
    Auto = 0,
    None,
    FileSystem,
    Redis,
    Npgsql,
}

public sealed record FusionTestHostOptions
{
    private const string DbName = "fusion_tests";

    // Used only by the FusionTestHost constructor
    public RpcTestHostOptions Rpc { get; init; } = new() { Transport = RpcTestTransport.WebSocket };
    public FusionTestFeatures Features { get; init; } = FusionTestFeatures.None;
    public FusionTestDbType DbType { get; init; } = TestRunnerInfo.IsBuildAgent()
        ? FusionTestDbType.InMemory
        : FusionTestDbType.Sqlite;
    public OperationLogWatcherKind LogWatcher { get; init; } = OperationLogWatcherKind.Auto;
    // Which payload columns the _Operations and _Events rows use
    public DataFormat LogEntryFormat { get; init; } = DbLogEntrySerializer.Default.Format;
    // Auth and KeyValueStore use the in-memory services when these are set or when Db isn't requested
    public bool UseInMemoryAuthService { get; init; }
    public bool UseInMemoryKeyValueStore { get; init; }
    public LogLevel RpcCallLogLevel { get; init; } = LogLevel.None;

    public FilePath SqliteDbPath { get; init; } = TestBase.TempDir & $"{DbName}.db";
    public string RedisKeyPrefix { get; init; } = DbName;
    public string PostgreSqlConnectionString { get; init; } =
        $"Server=127.0.0.1;Database={DbName};Port=5432;User Id=postgres;Password=postgres;Enlist=false";
    public string MariaDbConnectionString { get; init; } =
        $"Server=127.0.0.1;Database={DbName};Port=3306;User=root;Password=mariadb";
    public string SqlServerConnectionString { get; init; } =
        $"Server=127.0.0.1,1433;Database={DbName};MultipleActiveResultSets=true;TrustServerCertificate=true;User Id=sa;Password=SqlServer1";

    // Gives the DB, its Sqlite file and the Redis keys the names TestBase uses for the given key
    public FusionTestHostOptions WithDbKey(string dbKey)
        => this with {
            SqliteDbPath = TestBase.TempDir & $"{DbName}_{dbKey}.db",
            RedisKeyPrefix = $"{DbName}_{dbKey}",
            PostgreSqlConnectionString = PostgreSqlConnectionString.Replace(DbName, $"{DbName}_{dbKey}"),
            MariaDbConnectionString = MariaDbConnectionString.Replace(DbName, $"{DbName}_{dbKey}"),
            SqlServerConnectionString = SqlServerConnectionString.Replace(DbName, $"{DbName}_{dbKey}"),
        };
}

/// <summary>
/// An <see cref="RpcTestHost"/> with Fusion on both sides. The DB, operations, auth, key-value store and
/// remote computed cache are registered only when <see cref="FusionTestHostOptions.Features"/> asks for them.
/// </summary>
public class FusionTestHost(ITestOutputHelper @out, FusionTestHostOptions? options = null)
    : RpcTestHost(@out, (options ?? new()).Rpc)
{
    private static readonly AsyncLock DbInitializeLock = new(LockReentryMode.CheckedFail);

#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private IRemoteComputedCache? _remoteComputedCache;

    public FusionTestHostOptions FusionOptions { get; set; } = options ?? new();
    public FusionTestFeatures Features => FusionOptions.Features;
    public FusionTestDbType DbType => FusionOptions.DbType;
    public ICommander Commander => ClientServices.Commander();

    public override async Task Start(CancellationToken cancellationToken = default)
    {
        if (HasFeature(FusionTestFeatures.Db)) {
            EnsureDbIsAvailable();
            await RecreateDb(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        await base.Start(cancellationToken).ConfigureAwait(false);
    }

    public override void AddDefaultServices(IServiceCollection services, bool isClient)
    {
        base.AddDefaultServices(services, isClient);
        if (Options.Transport is not (RpcTestTransport.WebSocket or RpcTestTransport.Http)) {
            if (Features != FusionTestFeatures.None)
                throw new NotSupportedException(
                    $"FusionTestHost features need the WebSocket or Http transport, not {Options.Transport}.");

            services.AddFusion();
            return;
        }

        var fusion = services.AddFusion();
        fusion.AddOperationReprocessor();
        fusion.AddFusionTime();
        if (isClient)
            AddClientServices(services, fusion);
        else
            AddServerServices(services, fusion);
    }

    public bool HasFeature(FusionTestFeatures feature)
        => (Features & feature) == feature;

    public FusionTestHost AddComputeService<TService, TImpl>(RpcServiceMode mode = RpcServiceMode.Default)
        where TService : class, IComputeService
        where TImpl : class, TService
    {
        ConfigureServices((services, isClient) => {
            var fusion = services.AddFusion();
            switch (Options.Transport) {
            case RpcTestTransport.WebSocket or RpcTestTransport.Http:
                if (isClient)
                    fusion.AddClient<TService>();
                else
                    fusion.AddService<TService, TImpl>(mode == RpcServiceMode.Default ? RpcServiceMode.Server : mode);
                break;
            default:
                fusion.AddService<TService, TImpl>(mode);
                break;
            }
        });
        return this;
    }

    public ValueTask<TestDbContext> CreateDbContext(CancellationToken cancellationToken = default)
        => ServerServices.GetRequiredService<DbHub<TestDbContext>>().CreateDbContext(readWrite: true, cancellationToken);

    public void EnsureDbIsAvailable()
    {
        if (!DbType.IsAvailable())
            throw new InvalidOperationException(
                $"The {DbType} test DB isn't available. Start it, or exclude these tests with "
                + $"\"Category!={TestCategories.RequiresDb}.{DbType}\".");
    }

    public async Task RecreateDb(bool mustLog = true, CancellationToken cancellationToken = default)
    {
        using var releaser = await DbInitializeLock.Lock(cancellationToken).ConfigureAwait(false);
        releaser.MarkLockedLocally();

        var sqliteDbPath = FusionOptions.SqliteDbPath;
        for (var i = 0; i < 10 && File.Exists(sqliteDbPath); i++) {
            try {
                File.Delete(sqliteDbPath);
                break;
            }
            catch {
                await TestHelpers.Delay(0.3, cancellationToken).ConfigureAwait(false);
            }
        }

        await using var dbContext = await CreateDbContext(cancellationToken).ConfigureAwait(false);
        await dbContext.Database.EnsureDeletedAsync(cancellationToken).ConfigureAwait(false);
        try {
            await dbContext.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch {
            // Intended - somehow it fails on GitHub build agent
        }
        if (mustLog)
            Out.WriteLine("DB is recreated.");
    }

    // Private methods

    private void AddServerServices(IServiceCollection services, FusionBuilder fusion)
    {
        var options = FusionOptions;
        var hasDb = HasFeature(FusionTestFeatures.Db);
        fusion = fusion.WithServiceMode(RpcServiceMode.Server, true);
        var fusionServer = fusion.AddWebServer();
#if !NETFRAMEWORK
        fusionServer.AddMvc().AddControllers();
#endif
        if (HasFeature(FusionTestFeatures.Auth)) {
            if (options.UseInMemoryAuthService || !hasDb)
                fusion.AddInMemoryAuthService();
            else
                fusion.AddDbAuthService<TestDbContext, DbAuthSessionInfo, DbAuthUser, long>();
        }
        if (HasFeature(FusionTestFeatures.KeyValueStore)) {
            if (options.UseInMemoryKeyValueStore || !hasDb)
                fusion.AddInMemoryKeyValueStore();
            else
                fusion.AddDbKeyValueStore<TestDbContext>();
        }
        if (!hasDb)
            return;

        services.AddPooledDbContextFactory<TestDbContext>(db => {
            switch (options.DbType) {
            case FusionTestDbType.Sqlite:
                db.UseSqlite($"Data Source={options.SqliteDbPath}");
                break;
            case FusionTestDbType.InMemory:
                db.UseInMemoryDatabase(options.SqliteDbPath)
                    .ConfigureWarnings(warnings => {
                        warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning);
                    });
                break;
            case FusionTestDbType.PostgreSql:
                db.UseNpgsql(options.PostgreSqlConnectionString, npgsql => {
                    npgsql.EnableRetryOnFailure(0);
                });
                db.UseNpgsqlHintFormatter();
                break;
            case FusionTestDbType.MariaDb:
#if NET5_0_OR_GREATER || NETCOREAPP
                var serverVersion = ServerVersion.AutoDetect(options.MariaDbConnectionString);
                db.UseMySql(options.MariaDbConnectionString, serverVersion, mySql => {
#else
                db.UseMySql(options.MariaDbConnectionString, mySql => {
#endif
                    mySql.EnableRetryOnFailure(0);
                });
                break;
            case FusionTestDbType.SqlServer:
                db.UseSqlServer(options.SqlServerConnectionString, sqlServer => {
                    sqlServer.EnableRetryOnFailure(0);
                });
                break;
            default:
                throw new NotSupportedException();
            }
            db.EnableSensitiveDataLogging();
        });
        services.AddDbContextServices<TestDbContext>(db => {
            // Registered after AddOperations' TryAddSingleton, so this is the one that resolves
            db.Services.AddSingleton(_ => DbLogEntrySerializer.Default with {
                Format = options.LogEntryFormat,
            });
            if (HasFeature(FusionTestFeatures.Operations)) {
                var logWatcher = ResolveLogWatcher(options);
                if (logWatcher is OperationLogWatcherKind.Redis)
                    db.AddRedisDb("127.0.0.1", options.RedisKeyPrefix);
                db.AddOperations(operations => {
                    if (logWatcher is OperationLogWatcherKind.None)
                        return;

                    operations.ConfigureOperationLogReader(_ => new() {
                        // Enable this if you debug multi-host invalidation
                        // MaxCommitDuration = TimeSpan.FromMinutes(5),
                    });
                    switch (logWatcher) {
                    case OperationLogWatcherKind.Redis:
                        operations.AddRedisOperationLogWatcher();
                        break;
                    case OperationLogWatcherKind.Npgsql:
                        operations.AddNpgsqlOperationLogWatcher();
                        break;
                    default:
                        operations.AddFileSystemOperationLogWatcher();
                        break;
                    }
                });
            }
            db.AddEntityResolver<long, DbUser>();
        });
    }

    private void AddClientServices(IServiceCollection services, FusionBuilder fusion)
    {
        if (HasFeature(FusionTestFeatures.Auth))
            fusion.AddAuthClient();

        var callLogLevel = FusionOptions.RpcCallLogLevel;
#if !NETFRAMEWORK
        services.AddSingleton(_ => RpcPeerOptions.Default.WithFusionServerOverrides() with {
            UseRandomHandshakeIndex = true,
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcServerPeer(hub, route) { CallLogLevel = callLogLevel }
                : new RpcClientPeer(hub, route) { CallLogLevel = callLogLevel },
        });
#else
        services.AddSingleton(_ => RpcPeerOptions.Default with {
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcServerPeer(hub, route) { CallLogLevel = callLogLevel }
                : new RpcClientPeer(hub, route) { CallLogLevel = callLogLevel },
        });
#endif
        // Shared by every client container of this host, so it survives NewClient()
        if (HasFeature(FusionTestFeatures.RemoteComputedCache))
            services.AddSingleton(c => {
                lock (_lock) {
                    return _remoteComputedCache ??=
                        new InMemoryRemoteComputedCache(InMemoryRemoteComputedCache.Options.Default, c);
                }
            });
    }

    private static OperationLogWatcherKind ResolveLogWatcher(FusionTestHostOptions options)
        => options.LogWatcher is OperationLogWatcherKind.Auto
            ? options.DbType is FusionTestDbType.PostgreSql
                ? OperationLogWatcherKind.Npgsql
                : OperationLogWatcherKind.FileSystem
            : options.LogWatcher;
}

public static class FusionTestHostExt
{
    // Configures, starts and returns a host whose DB is named after the test class;
    // dispose it with "await using"
    public static Task<FusionTestHost> NewFusionHost(
        this TestBase test,
        Action<FusionTestHost>? configure = null,
        FusionTestHostOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options = (options ?? new()).WithDbKey(test.LongTestNameHash);
        var host = new FusionTestHost(test.Out, options);
        return RpcTestHost.StartNew(host, configure, cancellationToken);
    }
}
