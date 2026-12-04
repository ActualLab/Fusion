using System.Diagnostics;
using ActualLab.Fusion.Testing;
using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ChurnTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly string NL = Environment.NewLine;
    private const string SeedVariable = "MESH_CHURN_SEED";
    private const string SecondsVariable = "MESH_CHURN_SECONDS";
    private const int DefaultSeed = 20260101;
    private const int DefaultSeconds = 10;
    private const int MaxMembers = 6;
    private const int MaxCuts = 3;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OpTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ConvergenceTimeout = TimeSpan.FromSeconds(10);

    [Fact(Timeout = 900_000)]
    public async Task RandomChurnShouldKeepRoutingCorrect()
    {
        // arrange
        var seed = GetEnvInt(SeedVariable, DefaultSeed);
        var seconds = GetEnvInt(SecondsVariable, DefaultSeconds);
        Out.WriteLine($"Churn: seed={seed}, duration={seconds}s");
        var logRing = new LogRing();
        await using var mesh = new TestMesh(configureServices: (node, services) => {
            ConfigureWaitingReroutes(node, services);
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.Information).AddProvider(new LogRing.NodeLogProvider(logRing, node.Id.Value)));
        });
        var run = new ChurnRun(mesh, seed, TimeSpan.FromSeconds(seconds), logRing);

        // act
        await run.Execute();

        // assert
        Out.WriteLine(run.GetReport());
        run.Problems.Should().BeEmpty(
            "{0}\n{1}", $"seed={seed}, duration={seconds}s (replay: {SeedVariable}={seed} {SecondsVariable}={seconds})",
            run.GetProblemDetails());
    }

    private static void ConfigureWaitingReroutes(TestMeshNode node, IServiceCollection services)
        => services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = MeshRouter.RouterFactory,
            ReroutingDelays = RetryDelaySeq.Fixed(0.05),
            MaxInboundReroutes = int.MaxValue,
        });

    private static int GetEnvInt(string name, int defaultValue)
        => int.TryParse(Environment.GetEnvironmentVariable(name), out var value) ? value : defaultValue;

    // Nested types

    private sealed class LogRing : ILoggerProvider
    {
        private readonly ConcurrentQueue<(long Ms, string Text)> _entries = new();
        private long _origin = Stopwatch.GetTimestamp();

        public void Reset()
        {
            _origin = Stopwatch.GetTimestamp();
            _entries.Clear();
        }

        public string GetEntries(long fromMs, long toMs, int limit)
            => string.Join(NL, _entries.ToArray()
                .Where(x => x.Ms >= fromMs && x.Ms <= toMs)
                .Take(limit)
                .Select(x => $"    t={x.Ms}ms {x.Text}"));

        public ILogger CreateLogger(string categoryName)
            => new RingLogger(this, categoryName);

        public sealed class NodeLogProvider(LogRing ring, string nodeId) : ILoggerProvider
        {
            public ILogger CreateLogger(string categoryName)
                => new RingLogger(ring, $"{nodeId}/{categoryName}");

            public void Dispose()
            { }
        }

        public void Dispose()
        { }

        private void Add(string category, LogLevel level, string message, Exception? error)
        {
            var ms = (long)Stopwatch.GetElapsedTime(_origin).TotalMilliseconds;
            var text = $"[{level}] {category.Replace("ActualLab.Rpc.", "").Replace("Infrastructure.", "")}: {message}"
                + (error is null ? "" : $" ({error.GetType().Name}: {error.Message})");
            _entries.Enqueue((ms, text.Length > 400 ? text[..400] : text));
            while (_entries.Count > 50_000)
                _entries.TryDequeue(out _);
        }

        private sealed class RingLogger(LogRing ring, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel)
                => logLevel >= LogLevel.Information;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
                => ring.Add(category, logLevel, formatter.Invoke(state, exception), exception);
        }
    }

    private readonly record struct CallRecord(
        int Shard, string NodeId, long MinVersion, long EndVersion, long StartMs, long EndMs, string Caller);

    private sealed class ChurnRun(TestMesh mesh, int seed, TimeSpan duration, LogRing logRing)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Dictionary<long, string?[]> _owners = new();
        private readonly List<(long Ms, string Text)> _events = new();
        private readonly Dictionary<string, int> _eventCounts = new();
        private readonly ConcurrentDictionary<string, long> _removedAtMs = new(StringComparer.Ordinal);
        private readonly List<List<CallRecord>> _callLists = new();
        private readonly ConcurrentQueue<string> _problems = new();
        private readonly ConcurrentDictionary<string, int> _failureCounts = new(StringComparer.Ordinal);
        private readonly List<(TestMeshNode A, TestMeshNode B, long DueMs)> _cuts = new();
        private readonly List<(TestMeshNode Node, long DueMs)> _pendingRemovals = new();
        private TestMeshNode[] _live = [];
        private TestMeshNode[] _callable = [];
        private int _nextNodeIndex;
        private long _nodeCallCount;

        public IReadOnlyCollection<string> Problems => _problems;
        private int ShardCount => mesh.ShardScheme.ShardCount;

        public async Task Execute()
        {
            var members = new List<TestMeshNode>();
            for (var i = 0; i < 4; i++)
                members.Add(await AddMember());
            var clients = new List<TestMeshNode> {
                await mesh.AddClient("c0"),
                await mesh.AddClient("c1"),
            };
            Publish();

            var captured = new List<(TestMeshNode Client, int Shard, Computed<NodeValue> Computed)>();
            foreach (var client in clients)
                foreach (var shard in new[] { 0, 2, 5, 7, 9, 11 })
                    captured.Add((client, shard, await Computed.Capture(() => client.Service.Get(shard, "c"))));

            _clock.Restart();
            logRing.Reset();
            using var loadCts = new CancellationTokenSource();
            var callers = clients.Concat(clients).Append(members[0]).ToList();
            var loadTasks = callers
                .Select((caller, index) => {
                    var calls = new List<CallRecord>();
                    lock (_callLists)
                        _callLists.Add(calls);
                    return Task.Run(() => RunLoad(caller, index, calls, loadCts.Token));
                })
                .ToList();

            try {
                await RunDriver(members[0]);
            }
            catch (Exception e) {
                AddProblem($"[driver] {e.GetType().Name}: {e.Message}\n{e}");
            }

            try {
                await Finish();
            }
            catch (Exception e) {
                AddProblem($"[finish] {e.GetType().Name}: {e.Message}\n{e}");
            }

            await loadCts.CancelAsync();
            try {
                await Task.WhenAll(loadTasks).WaitAsync(CallTimeout + TimeSpan.FromSeconds(30));
            }
            catch (Exception e) {
                AddProblem($"[C] load loops did not finish after churn: {e.GetType().Name}: {e.Message}");
            }

            CheckPlacement();
            await CheckConvergence(captured, clients);
        }

        public string GetReport()
        {
            var calls = _callLists.Sum(x => x.Count);
            var failures = string.Join(", ", _failureCounts.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));
            var events = string.Join(", ", _eventCounts.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));
            return $"Churn report: seed={seed}, duration={duration.TotalSeconds:0}s, shard calls ok={calls}, "
                + $"node calls={Interlocked.Read(ref _nodeCallCount)}, final version={mesh.State.Version}\n"
                + $"  events: {events}\n"
                + $"  failures: {(failures.Length == 0 ? "none" : failures)}\n"
                + $"  problems: {_problems.Count}";
        }

        public string GetProblemDetails()
            => _problems.Count == 0 ? "" : string.Join("\n---\n", _problems.Take(10));

        // Driver

        private async Task RunDriver(TestMeshNode protectedNode)
        {
            var rng = new Random(seed);
            while (_clock.Elapsed < duration) {
                var now = _clock.ElapsedMilliseconds;
                await ProcessDue(now);

                var kind = rng.Next(100);
                var members = mesh.Nodes.Where(x => x.IsMember && !x.IsDisposed).ToList();
                var removable = members.Where(x => x != protectedNode).ToList();
                var canRemove = members.Count > 2 && removable.Count > 0;
                if (kind < 30)
                    await MoveShard(rng, members, useSubset: false);
                else if (kind < 52)
                    await MoveShard(rng, members, useSubset: true);
                else if (kind < 60 && mesh.State.OrderedNodes.Length < MaxMembers)
                    await Op("add", AddMember);
                else if (kind < 67 && canRemove)
                    await StopMember(removable[rng.Next(removable.Count)]);
                else if (kind < 74 && canRemove)
                    await CrashMember(removable[rng.Next(removable.Count)], rng);
                else if (kind >= 74 && _cuts.Count < MaxCuts && _live.Length >= 2)
                    CutLink(rng);
                else
                    await MoveShard(rng, members, useSubset: false);

                await Task.Delay(rng.Next(1, 8));
            }
        }

        private async Task ProcessDue(long now)
        {
            foreach (var cut in _cuts.Where(x => x.DueMs <= now).ToList()) {
                mesh.Network.Heal(cut.A.Endpoint, cut.B.Endpoint);
                _cuts.Remove(cut);
                Log("heal", $"{cut.A.Id}<->{cut.B.Id}");
            }
            foreach (var removal in _pendingRemovals.Where(x => x.DueMs <= now).ToList()) {
                _pendingRemovals.Remove(removal);
                await Op("remove-crashed", async () => {
                    await mesh.RemoveNode(removal.Node);
                    return removal.Node;
                }, removal.Node.Id.Value);
            }
        }

        private async Task MoveShard(Random rng, List<TestMeshNode> members, bool useSubset)
        {
            var shard = rng.Next(ShardCount);
            var target = members[rng.Next(members.Count)];
            if (!useSubset) {
                await Op("move", async () => {
                    await mesh.MoveShard(shard, target);
                    return target;
                }, $"#{shard}->{target.Id}");
                return;
            }

            var subset = _live.Where(_ => rng.Next(2) == 0).ToArray();
            if (subset.Length == 0)
                subset = [_live[rng.Next(_live.Length)]];
            var applyLater = rng.Next(100) < 80;
            var delayMs = rng.Next(0, 10);
            await Op("move-subset", async () => {
                await mesh.MoveShard(shard, target, subset);
                Publish();
                if (applyLater) {
                    await Task.Delay(delayMs);
                    await mesh.Apply();
                }
                return target;
            }, $"#{shard}->{target.Id} views={string.Join(",", subset.Select(x => x.Id))} applyLater={applyLater}");
        }

        private async Task StopMember(TestMeshNode node)
        {
            _removedAtMs[node.Id.Value] = _clock.ElapsedMilliseconds;
            Unpublish(node);
            await Op("stop", async () => {
                await mesh.StopGracefully(node);
                return node;
            }, node.Id.Value);
        }

        private async Task CrashMember(TestMeshNode node, Random rng)
        {
            _removedAtMs[node.Id.Value] = _clock.ElapsedMilliseconds;
            Unpublish(node);
            await Op("crash", async () => {
                await mesh.Crash(node);
                return node;
            }, node.Id.Value);
            _pendingRemovals.Add((node, _clock.ElapsedMilliseconds + rng.Next(10, 200)));
        }

        private void CutLink(Random rng)
        {
            var a = _live[rng.Next(_live.Length)];
            var b = _live[rng.Next(_live.Length)];
            if (a == b || mesh.Network.IsCut(a.Endpoint, b.Endpoint))
                return;

            mesh.Network.Cut(a.Endpoint, b.Endpoint);
            _cuts.Add((a, b, _clock.ElapsedMilliseconds + rng.Next(20, 400)));
            Log("cut", $"{a.Id}<->{b.Id}");
        }

        private async Task<TestMeshNode> AddMember()
        {
            var node = await mesh.AddNode($"n{_nextNodeIndex++}");
            Publish();
            return node;
        }

        private async Task Op(string name, Func<Task<TestMeshNode>> operation, string? details = null)
        {
            Log(name, details ?? "");
            await operation.Invoke().WaitAsync(OpTimeout);
            Publish();
            Log(name + "-done", details ?? "");
        }

        private async Task Finish()
        {
            foreach (var removal in _pendingRemovals.ToList()) {
                _pendingRemovals.Remove(removal);
                await mesh.RemoveNode(removal.Node).WaitAsync(OpTimeout);
            }
            foreach (var cut in _cuts.ToList())
                mesh.Network.Heal(cut.A.Endpoint, cut.B.Endpoint);
            _cuts.Clear();
            Publish();
            await mesh.Apply().WaitAsync(OpTimeout);
            Log("finish", $"version={mesh.State.Version}");
        }

        private void Publish()
        {
            var live = mesh.Nodes.Where(x => !x.IsDisposed).ToArray();
            _live = live;
            _callable = live.Where(x => x.IsMember && mesh.State.OrderedNodes.Any(y => y.Id == x.Id)).ToArray();
            var state = mesh.State;
            if (_owners.ContainsKey(state.Version))
                return;

            var map = state.GetShardMap(mesh.ShardScheme);
            _owners[state.Version] = Enumerable.Range(0, ShardCount).Select(i => map[i]?.Id.Value).ToArray();
        }

        private void Unpublish(TestMeshNode node)
        {
            _live = _live.Where(x => x != node).ToArray();
            _callable = _callable.Where(x => x != node).ToArray();
        }

        private void Log(string kind, string details)
        {
            lock (_events)
                _events.Add((_clock.ElapsedMilliseconds, $"{kind} {details}".TrimEnd()));
            if (!kind.EndsWith("-done"))
                _eventCounts[kind] = _eventCounts.GetValueOrDefault(kind) + 1;
        }

        // Load

        private async Task RunLoad(TestMeshNode caller, int loopIndex, List<CallRecord> calls, CancellationToken cancellationToken)
        {
            var rng = new Random(seed + 1000 + loopIndex);
            while (!cancellationToken.IsCancellationRequested) {
                try {
                    if (rng.Next(10) == 0)
                        await CallNode(caller, rng);
                    else
                        await CallShard(caller, rng, calls);
                }
                catch (Exception e) {
                    AddProblem($"[load] unexpected {e.GetType().Name}: {e.Message}");
                }
            }
        }

        private async Task CallShard(TestMeshNode caller, Random rng, List<CallRecord> calls)
        {
            var shard = rng.Next(ShardCount);
            var minVersion = GetMinAppliedVersion();
            var startMs = _clock.ElapsedMilliseconds;
            var task = caller.Service.GetDirect(shard, "k");
            try {
                var result = await task.WaitAsync(CallTimeout);
                calls.Add(new CallRecord(
                    shard, result.NodeId, minVersion, mesh.State.Version, startMs, _clock.ElapsedMilliseconds,
                    caller.Id.Value));
            }
            catch (TimeoutException) when (!task.IsCompleted) {
                ObserveLater(task);
                Fail("C-hang", $"[C] GetDirect(#{shard}) from {caller.Id} hung for {CallTimeout.TotalSeconds}s", startMs);
            }
            catch (Exception e) {
                Fail("B-shard-call", $"[B] GetDirect(#{shard}) from {caller.Id} failed: {Describe(e)}", startMs);
            }
        }

        private async Task CallNode(TestMeshNode caller, Random rng)
        {
            var callable = _callable;
            if (callable.Length == 0)
                return;

            var target = callable[rng.Next(callable.Length)];
            var startMs = _clock.ElapsedMilliseconds;
            Interlocked.Increment(ref _nodeCallCount);
            var task = caller.Service.GetNodeId(target.Id);
            try {
                var result = await task.WaitAsync(CallTimeout);
                if (result != target.Id.Value)
                    Fail("A-node-call", $"[A] GetNodeId({target.Id}) from {caller.Id} was served by {result}", startMs);
            }
            catch (TimeoutException) when (!task.IsCompleted) {
                ObserveLater(task);
                Fail("C-hang", $"[C] GetNodeId({target.Id}) from {caller.Id} hung for {CallTimeout.TotalSeconds}s", startMs);
            }
            catch (Exception e) {
                var endMs = _clock.ElapsedMilliseconds;
                var isGone = IsNodeGone(e);
                if (isGone && _removedAtMs.TryGetValue(target.Id.Value, out var removedAtMs) && removedAtMs <= endMs)
                    return;

                Fail("B-node-call", $"[B] GetNodeId({target.Id}) from {caller.Id} failed"
                    + $" (removedAt={_removedAtMs.GetValueOrDefault(target.Id.Value, -1)}ms): {Describe(e)}", startMs);
            }
        }

        private long GetMinAppliedVersion()
        {
            var result = long.MaxValue;
            foreach (var node in _live) {
                try {
                    if (!node.IsDisposed)
                        result = Math.Min(result, node.MeshHub.AppliedState.Value.Version);
                }
                catch (ObjectDisposedException) {
                    // The node was stopped concurrently
                }
            }
            return result == long.MaxValue ? 0 : result;
        }

        private static bool IsNodeGone(Exception? e)
        {
            for (; e != null; e = e.InnerException)
                if (e is MeshNodeGoneException)
                    return true;
            return false;
        }

        private static string Describe(Exception e)
        {
            var stack = (e.StackTrace ?? "").Split('\n').Take(4).Select(x => x.Trim());
            var inner = e.InnerException is { } i ? $" <- {i.GetType().Name}: {i.Message}" : "";
            return $"{e.GetType().Name}: {e.Message}{inner} | {string.Join(" / ", stack)}";
        }

        private static void ObserveLater(Task task)
            => _ = task.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

        private void Fail(string kind, string message, long startMs)
        {
            _failureCounts.AddOrUpdate(kind, 1, (_, count) => count + 1);
            AddProblem($"{message}\n  window={startMs}..{_clock.ElapsedMilliseconds}ms\n{GetTimeline(startMs, _clock.ElapsedMilliseconds)}");
        }

        private void AddProblem(string message)
            => _problems.Enqueue(message);

        private string GetTimeline(long startMs, long endMs)
        {
            var logs = logRing.GetEntries(startMs - 30, endMs + 30, 40);
            lock (_events) {
                var lines = _events.ToArray()
                    .Where(x => x.Ms >= startMs - 100 && x.Ms <= endMs + 100)
                    .Take(25)
                    .Select(x => $"    t={x.Ms}ms {x.Text}");
                return "  events around:" + NL + string.Join(NL, lines) + NL + "  rpc logs around:" + NL + logs;
            }
        }

        // Checks

        private void CheckPlacement()
        {
            var violationCount = 0;
            foreach (var record in _callLists.SelectMany(x => x)) {
                var isLegit = false;
                var missingVersions = 0;
                for (var version = record.MinVersion; version <= record.EndVersion && !isLegit; version++) {
                    if (_owners.TryGetValue(version, out var owners))
                        isLegit = owners[record.Shard] == record.NodeId;
                    else
                        missingVersions++;
                }
                if (isLegit)
                    continue;

                violationCount++;
                if (violationCount > 20)
                    continue;

                var expected = string.Join(", ", Enumerable.Range((int)record.MinVersion, (int)(record.EndVersion - record.MinVersion + 1))
                    .Select(v => $"v{v}={(_owners.TryGetValue(v, out var o) ? o[record.Shard] : "?")}"));
                Fail("A-placement",
                    $"[A] GetDirect(#{record.Shard}) from {record.Caller} was served by {record.NodeId}, "
                    + $"but legit owners during versions {record.MinVersion}..{record.EndVersion} were: {expected} "
                    + $"(missing versions: {missingVersions})",
                    record.StartMs);
            }
            if (violationCount > 20)
                AddProblem($"[A] ... {violationCount - 20} more placement violations");
        }

        private async Task CheckConvergence(
            List<(TestMeshNode Client, int Shard, Computed<NodeValue> Computed)> captured,
            List<TestMeshNode> clients)
        {
            var tasks = captured.Select(async item => {
                var mapped = mesh.GetShardNode(item.Shard)!.Id.Value;
                try {
                    await ComputedTest.When(async ct => {
                        var value = await item.Computed.Use(ct);
                        value.NodeId.Should().Be(mapped);
                    }, ConvergenceTimeout);
                }
                catch (Exception e) {
                    AddProblem($"[D] computed Get(#{item.Shard}, \"c\") of {item.Client.Id} did not settle on {mapped}: "
                        + $"{e.GetType().Name}: {e.Message}");
                }
            });
            var directTasks = clients.SelectMany(client => Enumerable.Range(0, ShardCount).Select(async shard => {
                var mapped = mesh.GetShardNode(shard)!.Id.Value;
                try {
                    var result = await client.Service.GetDirect(shard, "x").WaitAsync(ConvergenceTimeout);
                    if (result.NodeId != mapped)
                        AddProblem($"[D] final GetDirect(#{shard}) from {client.Id} was served by {result.NodeId}, mapped to {mapped}");
                }
                catch (Exception e) {
                    AddProblem($"[D] final GetDirect(#{shard}) from {client.Id} failed: {Describe(e)}");
                }
            }));
            await Task.WhenAll(tasks.Concat(directTasks));
        }
    }
}
