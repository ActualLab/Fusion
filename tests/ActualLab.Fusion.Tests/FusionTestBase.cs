using ActualLab.IO;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests;

/// <summary>
/// An adapter over a WebSocket <see cref="FusionTestHost"/> for the test classes that configure
/// their containers through the RpcTestBase hooks. <see cref="Features"/> picks the host features.
/// </summary>
public abstract class FusionTestBase : RpcTestBase
{
    public FusionTestDbType DbType { get; set; } = TestRunnerInfo.IsBuildAgent()
        ? FusionTestDbType.InMemory
        : FusionTestDbType.Sqlite;
    public bool IsConsoleApp { get; set; } = false;
    public bool UseOperationLogChangeTracking { get; set; } = true;
    public bool UseRedisOperationLogChangeTracking { get; set; } = !TestRunnerInfo.IsBuildAgent();
    public bool UseNpgsqlOperationLogChangeTracking { get; set; } = !TestRunnerInfo.IsBuildAgent();
    // Which payload columns the _Operations and _Events rows of this test use
    public DataFormat LogEntryFormat { get; set; } = DbLogEntrySerializer.Default.Format;
    public bool UseInMemoryKeyValueStore { get; set; }
    public bool UseInMemoryAuthService { get; set; }
    public bool UseRemoteComputedCache { get; set; }
    public LogLevel RpcCallLogLevel { get; set; } = LogLevel.None;

    public string RedisKeyPrefix { get; protected set; }
    public FilePath SqliteDbPath { get; protected set; }
    public string PostgreSqlConnectionString { get; protected set; }
    public string MariaDbConnectionString { get; protected set; }
    public string SqlServerConnectionString { get; protected set; }

    public new FusionTestHost Host => (FusionTestHost)base.Host;

    protected virtual FusionTestFeatures Features => FusionTestFeatures.All;

    protected FusionTestBase(ITestOutputHelper @out) : base(@out)
    {
        // LongTestNameHash ensures each test class has its own DB
        var dbOptions = new FusionTestHostOptions().WithDbKey(LongTestNameHash);
        RedisKeyPrefix = dbOptions.RedisKeyPrefix;
        SqliteDbPath = dbOptions.SqliteDbPath;
        PostgreSqlConnectionString = dbOptions.PostgreSqlConnectionString;
        MariaDbConnectionString = dbOptions.MariaDbConnectionString;
        SqlServerConnectionString = dbOptions.SqlServerConnectionString;
    }

    public override async Task InitializeAsync()
    {
        var host = Host;
        if (host.HasFeature(FusionTestFeatures.Db)) {
            // Throws when the DB isn't available: the runner excludes such classes by their RequiresDb trait
            if (!IsConsoleApp)
                host.EnsureDbIsAvailable();
            await host.RecreateDb(mustLog: !IsConsoleApp);
        }
        await host.StartHostedServices();
    }

    // Always false once InitializeAsync succeeded; regression tests that predate the reported skips still call it
    protected virtual bool MustSkip()
        => !DbType.IsAvailable();

    protected override RpcTestHost CreateHost()
    {
        var features = Features;
        if (UseRemoteComputedCache)
            features |= FusionTestFeatures.RemoteComputedCache;
        var options = new FusionTestHostOptions {
            Rpc = HostOptions with { ControllerAssembly = GetType().Assembly },
            Features = features,
            DbType = DbType,
            LogWatcher = GetLogWatcher(),
            LogEntryFormat = LogEntryFormat,
            UseInMemoryAuthService = UseInMemoryAuthService,
            UseInMemoryKeyValueStore = UseInMemoryKeyValueStore,
            RpcCallLogLevel = RpcCallLogLevel,
            SqliteDbPath = SqliteDbPath,
            RedisKeyPrefix = RedisKeyPrefix,
            PostgreSqlConnectionString = PostgreSqlConnectionString,
            MariaDbConnectionString = MariaDbConnectionString,
            SqlServerConnectionString = SqlServerConnectionString,
        };
        var host = new FusionTestHost(Out, options) { MustAddDefaultServices = false };
        host.ConfigureServices((services, isClient) => {
            ConfigureServices(services, isClient);
            ConfigureTestServices(services, isClient);
        });
        return host;
    }

    protected ValueTask<TestDbContext> CreateDbContext(CancellationToken cancellationToken = default)
        => Host.CreateDbContext(cancellationToken);

    // Private methods

    private OperationLogWatcherKind GetLogWatcher()
    {
        if (!UseOperationLogChangeTracking)
            return OperationLogWatcherKind.None;
        // Both flags are set by default, so PostgreSql classes get the Npgsql watcher and the others Redis
        if (DbType == FusionTestDbType.PostgreSql
            && UseRedisOperationLogChangeTracking == UseNpgsqlOperationLogChangeTracking)
            return OperationLogWatcherKind.Auto;

        if (UseRedisOperationLogChangeTracking)
            return OperationLogWatcherKind.Redis;

        return DbType == FusionTestDbType.PostgreSql
            ? OperationLogWatcherKind.Npgsql
            : OperationLogWatcherKind.FileSystem;
    }
}
