using ActualLab.Fusion.Mesh;
using Pastel;

namespace Samples.MeshRpc;

/// <summary>
/// The process-wide mesh state of this sample: every distributed <see cref="Host"/> registers its node here.
/// A real cluster gets the same from a service registry or a lock-based watcher instead.
/// </summary>
public static class MeshRegistry
{
    private static readonly Lock Lock = new();
    private static ImmutableDictionary<string, Host> _hosts = ImmutableDictionary<string, Host>.Empty;

    public static ShardScheme CounterShards { get; }
        = new("counters", MeshSettings.ShardCount, MeshSettings.CounterRole);
    public static MutableState<MeshState> State { get; }
    public static IReadOnlyCollection<Host> Hosts => _hosts.Values.ToList();

    static MeshRegistry()
    {
        State = StateFactory.Default.NewMutable(MeshState.Empty);
        _ = Task.Run(async () => {
            await foreach (var (state, _) in State.Computed.Changes(FixedDelayer.NoneUnsafe))
                Console.WriteLine(state.GetShardMap(CounterShards).ToString().PastelBg(ConsoleColor.DarkBlue));
        });
    }

    public static void Register(Host host)
    {
        lock (Lock) {
            if (_hosts.ContainsKey(host.Id))
                return;

            _hosts = _hosts.Add(host.Id, host);
            State.Value = State.Value.WithNode(host.Node);
        }
    }

    public static void Unregister(Host host)
    {
        lock (Lock) {
            if (!_hosts.ContainsKey(host.Id))
                return;

            _hosts = _hosts.Remove(host.Id);
            State.Value = State.Value.WithoutNode(host.Node.Id);
        }
    }
}
