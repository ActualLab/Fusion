using System.Diagnostics;
using System.Diagnostics.Metrics;
using ActualLab.Fusion.Diagnostics;
using ActualLab.Fusion.Interception;
using ActualLab.Interception.Serialization;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Fusion.Client.Caching;

/// <summary>
/// Abstract base class for remote computed caches that handle serialization
/// and version-based cache invalidation.
/// </summary>
public abstract partial class RemoteComputedCache : RpcServiceBase, IRemoteComputedCache
{
    // A part of the stored version, so changing it clears every cache that has a version.
    // Must be changed together with the serialized layout of RpcCacheValue.
    private const string DataVersion = "2";

    public static RpcCacheKey VersionKey { get; set; } = new("Version", default);

    /// <summary>
    /// Configuration options for <see cref="RemoteComputedCache"/>.
    /// </summary>
    public record Options(string Version = "")
    {
        public static Options Default { get; set; } = new();

        public LogLevel LogLevel { get; init; } = LogLevel.Debug;
    }

    protected ArgumentListSerializer ArgumentListSerializer
        => field ??= Hub.WireFormats.DefaultFormat.ArgumentListSerializer;
    protected RpcMethodResolver AnyMethodResolver => field ??= Hub.ServiceRegistry.AnyMethodResolver;
    protected ILogger? DefaultLog;

    public Options Settings { get; }
    public Task WhenInitialized { get; protected set; } = Task.CompletedTask;

    protected RemoteComputedCache(Options settings, IServiceProvider services, bool initialize = true)
        : base(services)
    {
        Settings = settings;
        DefaultLog = Log.IfEnabled(Settings.LogLevel);
        if (initialize)
            // ReSharper disable once VirtualMemberCallInConstructor
#pragma warning disable MA0040, CA2214
            WhenInitialized = Initialize(settings.Version);
#pragma warning restore MA0040, CA2214
    }

    public virtual async Task Initialize(string version, CancellationToken cancellationToken = default)
    {
        if (version.IsNullOrEmpty()) {
            DefaultLog?.Log(Settings.LogLevel, "Initialize: no version -> will reuse cache content");
            return;
        }

        var expectedData = EncodingExt.Utf8NoBom.GetBytes($"{DataVersion}:{version}");
        var entry = default(RpcCacheValue);
        try {
            entry = await Get(VersionKey, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (!e.IsCancellationOf(cancellationToken)) {
            // It's either corrupted or stored in an older format, so it's a version mismatch
            Log.LogWarning(e, "Initialize: couldn't read the version");
        }
        if (entry is not null && entry.Data.Span.SequenceEqual(expectedData)) {
            DefaultLog?.Log(Settings.LogLevel, "Initialize: version match -> will reuse cache content");
            return;
        }

        DefaultLog?.Log(Settings.LogLevel, "Initialize: version mismatch -> will clear cache content");
        await Clear(cancellationToken).ConfigureAwait(false);
        Set(VersionKey, new RpcCacheValue(expectedData, []));
    }

    public ValueTask<RpcCacheEntry?> Get(
        ComputeMethodInput input,
        RpcCacheKey key,
        CancellationToken cancellationToken)
    {
        var requestCount = FusionInstruments.RemoteComputedCacheRequestCount.IfEnabled();
        var lookupDuration = FusionInstruments.RemoteComputedCacheLookupDuration.IfEnabled();
        return requestCount is not null || lookupDuration is not null
            ? GetImpl(key, requestCount, lookupDuration, cancellationToken)
            : GetImpl(key, mustRethrowError: false, cancellationToken);
    }

    public abstract ValueTask<RpcCacheValue?> Get(RpcCacheKey key, CancellationToken cancellationToken = default);
    public abstract void Set(RpcCacheKey key, RpcCacheValue value);
    public abstract void Remove(RpcCacheKey key);
    public abstract Task Clear(CancellationToken cancellationToken = default);

    // Protected methods

    protected Task WhenInitializedUnlessVersionKey(RpcCacheKey key) =>
        WhenInitialized.IsCompleted || ReferenceEquals(key, VersionKey)
            ? Task.CompletedTask
            : WhenInitialized;

    // Private methods

    private async ValueTask<RpcCacheEntry?> GetImpl(
        RpcCacheKey key,
        bool mustRethrowError,
        CancellationToken cancellationToken)
    {
        var methodDef = AnyMethodResolver[key.Name];
        if (methodDef is null)
            return null;

        try {
            if (!WhenInitialized.IsCompleted) {
                await WhenInitializedUnlessVersionKey(key).WaitAsync(cancellationToken).SilentAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }

            var entry = await Get(key, cancellationToken).ConfigureAwait(false);
            if (entry is null) {
                DefaultLog?.Log(Settings.LogLevel, "[?] {Key} -> miss", key);
                return null;
            }

            DefaultLog?.Log(Settings.LogLevel, "[?] {Key} -> hit", key);
            var resultList = methodDef.ResultListType.Factory.Invoke();
            ArgumentListSerializer.Deserialize(ref resultList, methodDef.HasPolymorphicResult, entry.Data);
            return new RpcCacheEntry(key, entry, resultList.Get0Untyped());
        }
        catch (Exception e) when (!e.IsCancellationOf(cancellationToken)) {
            Log.LogWarning("Read failed for key `{Key}`: {Type}({Message})",
                key, e.GetType().GetName(), e.Message);
            if (mustRethrowError)
                throw;

            return null;
        }
    }

    private async ValueTask<RpcCacheEntry?> GetImpl(
        RpcCacheKey key,
        Counter<long>? requestCount,
        Histogram<double>? lookupDuration,
        CancellationToken cancellationToken)
    {
        var startedAt = lookupDuration is not null ? CpuTimestamp.Now : default;
        var outcome = "cancel";
        try {
            var entry = await GetImpl(key, mustRethrowError: true, cancellationToken).ConfigureAwait(false);
            outcome = entry is null ? "miss" : "hit";
            return entry;
        }
        catch (Exception e) when (!e.IsCancellationOf(cancellationToken)) {
            outcome = "error";
            return null;
        }
        finally {
            var tags = new TagList { { "outcome", outcome } };
            requestCount?.Add(1, tags);
            lookupDuration?.Record(startedAt.Elapsed.TotalMilliseconds, tags);
        }
    }
}
