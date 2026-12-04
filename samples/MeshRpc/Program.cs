using ActualLab.Generators;
using ActualLab.Mathematics;
using Pastel;
using Samples.MeshRpc;
using Samples.MeshRpc.Services;
using static Samples.MeshRpc.HostFactorySettings;
using static Samples.MeshRpc.TestSettings;
using Host = Samples.MeshRpc.Host;

var stopTokenSource = new CancellationTokenSource();
var stopToken = stopTokenSource.Token;
Console.CancelKeyPress += (_, e) => {
    Console.WriteLine("Got Ctrl-C, stopping...".Pastel(ConsoleColor.Yellow));
    stopTokenSource.Cancel();
    e.Cancel = true;
};

_ = ReportStats(stopToken);
await AddHosts(stopToken).ConfigureAwait(false);
return;

// Only failed and warned calls print as they happen, so this is the only output a healthy run makes
async Task ReportStats(CancellationToken cancellationToken)
{
    var startedAt = CpuTimestamp.Now;
    while (!cancellationToken.IsCancellationRequested) {
        await Task.Delay(StatsPeriod, cancellationToken).SilentAwait(false);
        if (cancellationToken.IsCancellationRequested)
            return;

        Console.WriteLine(TestStats.Format(startedAt.Elapsed));
    }
}

async Task AddHosts(CancellationToken cancellationToken = default)
{
    var clientHost = new Host(-1);
    clientHost.Start();

    try {
        while (true) {
            var hostCount = MeshRegistry.Hosts.Count;
            var addProbability = (MaxHostCount - hostCount) / (MaxHostCount - MinHostCount);
            if (Random.Shared.NextDouble() <= addProbability)
                AddHost();

            await Task.Delay(HostTryAddPeriod.Next(), cancellationToken).ConfigureAwait(false);
        }
    }
    finally {
        await clientHost.DisposeAsync().ConfigureAwait(false);
        while (true) {
            var hosts = MeshRegistry.Hosts;
            if (hosts.Count == 0)
                break;

            Console.WriteLine($"Stopping hosts (remaining: {hosts.Count})");
            var host = hosts.First();
            await host.DisposeAsync().ConfigureAwait(false);
            await MeshRegistry.State.Computed.When(x => x[host.Node.Id] is null).ConfigureAwait(false);
        }
    }
}

static void AddHost()
{
    var hosts = MeshRegistry.Hosts;
    var freePortSlots = Enumerable.Range(0, (int)MaxHostCount).Except(hosts.Select(h => h.PortSlot)).ToList();
    if (freePortSlots.Count <= 0)
        return;

    var freePortSlot = freePortSlots[RandomShared.Next().PositiveModulo(freePortSlots.Count)];
    var host = new Host(freePortSlot);
    host.Start();
}
