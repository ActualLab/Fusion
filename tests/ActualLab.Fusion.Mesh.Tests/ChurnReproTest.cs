using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ChurnReproTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact(Timeout = 120_000)]
    public async Task ShardFlipsUnderLoadShouldNotFailCalls()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: (_, services) => services.AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = MeshRouter.RouterFactory,
            ReroutingDelays = RetryDelaySeq.Fixed(0.05),
            MaxInboundReroutes = int.MaxValue,
        }));
        var members = new List<TestMeshNode>();
        for (var i = 0; i < 3; i++)
            members.Add(await mesh.AddNode($"n{i}"));
        var clients = new[] { await mesh.AddClient("c0"), await mesh.AddClient("c1") };
        using var cts = new CancellationTokenSource();
        var failures = new ConcurrentQueue<Exception>();
        var failedCallers = new ConcurrentQueue<string>();
        var callCount = 0;
        var loops = clients.Concat(clients).Concat(new[] { members[0] })
            .Select(caller => Task.Run(async () => {
                while (!cts.IsCancellationRequested) {
                    try {
                        await caller.Service.GetDirect(0, "k").WaitAsync(TimeSpan.FromSeconds(30));
                        Interlocked.Increment(ref callCount);
                    }
                    catch (Exception e) {
                        failures.Enqueue(e);
                        failedCallers.Enqueue($"{caller.Id.Value}:{e.GetType().Name}:canBeCanceled={(e as OperationCanceledException)?.CancellationToken.CanBeCanceled}:isCanceled={(e as OperationCanceledException)?.CancellationToken.IsCancellationRequested}:inner={e.InnerException?.GetType().Name}");
                    }
                }
            }))
            .ToList();

        // act
        var rng = new Random(1);
        var stopAt = DateTime.UtcNow.AddSeconds(15);
        var flipCount = 0;
        while (DateTime.UtcNow < stopAt) {
            await mesh.MoveShard(0, members[rng.Next(members.Count)]);
            flipCount++;
        }
        await cts.CancelAsync();
        await Task.WhenAll(loops).WaitAsync(TimeSpan.FromSeconds(60));

        // assert
        Out.WriteLine($"flips={flipCount}, calls={callCount}, failures={failures.Count}");
        Out.WriteLine("failed callers: " + string.Join(",", failedCallers));
        failures.Should().BeEmpty();
    }
}
