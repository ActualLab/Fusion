using ActualLab.Channels;

namespace ActualLab.Rpc.Testing;

/// <summary>
/// Connects <see cref="RpcHub"/> instances of a simulated cluster in-process, one named host per hub.
/// Supports crashing hosts and cutting links between them.
/// </summary>
public sealed class RpcTestNetwork
{
#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private readonly Dictionary<string, RpcHub> _hubs = new(StringComparer.Ordinal);
    private readonly HashSet<(string, string)> _cuts = [];
    private readonly List<Link> _links = [];

    public void AddHost(string name, RpcHub hub)
    {
        lock (_lock) {
            if (!_hubs.TryAdd(name, hub))
                throw new InvalidOperationException($"Host '{name}' is already added.");
        }
    }

    public bool RemoveHost(string name)
    {
        List<Link> removedLinks;
        lock (_lock) {
            if (!_hubs.Remove(name))
                return false;

            removedLinks = TakeLinks(l => string.Equals(l.ClientHost, name, StringComparison.Ordinal)
                || string.Equals(l.ServerHost, name, StringComparison.Ordinal));
        }
        CompleteLinks(removedLinks);
        return true;
    }

    public void Cut(string host1, string host2)
    {
        List<Link> removedLinks;
        lock (_lock) {
            _cuts.Add(GetCutKey(host1, host2));
            removedLinks = TakeLinks(l => GetCutKey(l.ClientHost, l.ServerHost) == GetCutKey(host1, host2));
        }
        CompleteLinks(removedLinks);
    }

    public void Heal(string host1, string host2)
    {
        lock (_lock)
            _cuts.Remove(GetCutKey(host1, host2));
    }

    public bool IsCut(string host1, string host2)
    {
        lock (_lock)
            return _cuts.Contains(GetCutKey(host1, host2));
    }

    public RpcHub? GetHub(string name)
    {
        lock (_lock)
            return _hubs.GetValueOrDefault(name);
    }

    // Internal methods

    // An empty clientHost means the client doesn't belong to any host: it's never cut off
    internal RpcHub Connect(string clientHost, string serverHost, ChannelPair<ArrayOwner<byte>> channels)
    {
        lock (_lock) {
            if (clientHost.Length != 0 && !_hubs.ContainsKey(clientHost))
                throw new IOException($"Host '{clientHost}' is down.");
            if (!_hubs.TryGetValue(serverHost, out var serverHub))
                throw new IOException($"Host '{serverHost}' is down.");
            if (clientHost.Length != 0 && _cuts.Contains(GetCutKey(clientHost, serverHost)))
                throw new IOException($"Hosts '{clientHost}' and '{serverHost}' are disconnected.");

            _links.RemoveAll(static l => l.Channels.Channel1.Reader.Completion.IsCompleted);
            _links.Add(new Link(clientHost, serverHost, channels));
            return serverHub;
        }
    }

    // Private methods

    private List<Link> TakeLinks(Func<Link, bool> predicate)
    {
        var result = _links.Where(predicate).ToList();
        _links.RemoveAll(l => predicate.Invoke(l));
        return result;
    }

    private static void CompleteLinks(List<Link> links)
    {
        foreach (var link in links) {
            link.Channels.Channel1.Writer.TryComplete();
            link.Channels.Channel2.Writer.TryComplete();
        }
    }

    private static (string, string) GetCutKey(string host1, string host2)
        => string.CompareOrdinal(host1, host2) <= 0 ? (host1, host2) : (host2, host1);

    // Nested types

    private sealed record Link(string ClientHost, string ServerHost, ChannelPair<ArrayOwner<byte>> Channels);
}
