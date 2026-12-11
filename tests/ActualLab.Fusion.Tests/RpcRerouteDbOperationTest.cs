using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Fusion.Operations.Reprocessing;
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Rpc;
using MessagePack;

namespace ActualLab.Fusion.Tests;

// RpcCommandHandler re-runs the pipeline in the same CommandContext when a local execution is rerouted.
// The operation of the failed attempt used to stay there: the next attempt got its closed scope,
// and the scope providers disposed that scope - and its pooled master DbContext - a second time.
[Regression]
public class RpcRerouteDbOperationTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    [Fact]
    public async Task ReroutedCommandShouldRunInNewOperation()
    {
        if (MustSkip())
            return;

        // arrange
        var tester = (RerouteDbTester)Services.GetRequiredService<IRerouteDbTester>();
        tester.RerouteCount = 1;

        // act
        var attempt = await Services.Commander().Call(new RerouteDbTester_Run());

        // assert
        attempt.Should().Be(2, "the rerouted attempt must not fail on the closed scope of the first one");
        tester.ObservedUuids.Should().HaveCount(2);
        tester.ObservedUuids.Distinct().Should().HaveCount(2, "each attempt must get its own operation");
    }

    [Fact]
    public async Task CommittedCommandShouldNotBeRerouted()
    {
        if (MustSkip())
            return;

        // arrange
        var tester = (RerouteDbTester)Services.GetRequiredService<IRerouteDbTester>();
        tester.RerouteCount = 1;
        tester.MustCommitBeforeReroute = true;

        // act
        await Assert.ThrowsAsync<RpcRerouteException>(
            () => Services.Commander().Call(new RerouteDbTester_Run()));

        // assert
        tester.ExecutionCount.Should().Be(1, "re-executing a committed operation would apply it twice");
    }

    [Fact]
    public async Task RepeatedScopeDisposalShouldBeNoOp()
    {
        if (MustSkip())
            return;

        // arrange
        var tester = (RerouteDbTester)Services.GetRequiredService<IRerouteDbTester>();
        tester.MustDisposeScopeTwice = true;

        // act
        await Services.Commander().Call(new RerouteDbTester_Run());

        // assert
        tester.CompletionCount.Should().Be(1, "the scope provider's own dispose must not complete it again");
    }

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        if (isClient)
            return;

        var fusion = services.AddFusion();
        fusion.AddDistributedService<IRerouteDbTester, RerouteDbTester>();
        // A reroute caused by a route change reaches RpcCommandHandler as a cancellation the reprocessor
        // doesn't retry. Thrown by the handler, it would be retried there, so the reprocessor stays out.
        fusion.AddOperationReprocessor(_ => OperationReprocessor.Options.Default with {
            Filter = static (command, context)
                => command is not RerouteDbTester_Run && OperationReprocessor.Options.DefaultFilter(command, context),
        });
        services.AddSingleton<RpcOutboundCallOptions>(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = _ => static _ => RpcRef.Local,
            ReroutingDelays = RetryDelaySeq.Fixed(0.01),
        });
    }
}

public interface IRerouteDbTester : IComputeService
{
    [CommandHandler]
    public Task<int> OnRun(RerouteDbTester_Run command, CancellationToken cancellationToken = default);
}

public class RerouteDbTester(IServiceProvider services) : DbServiceBase<TestDbContext>(services), IRerouteDbTester
{
    private int _executionCount;
    private int _completionCount;

    public int RerouteCount { get; set; }
    public bool MustCommitBeforeReroute { get; set; }
    public bool MustDisposeScopeTwice { get; set; }
    public int ExecutionCount => Volatile.Read(ref _executionCount);
    public int CompletionCount => Volatile.Read(ref _completionCount);
    public List<string> ObservedUuids { get; } = [];

    public virtual async Task<int> OnRun(RerouteDbTester_Run command, CancellationToken cancellationToken = default)
    {
        var dbContext = await DbHub.CreateOperationDbContext(cancellationToken).ConfigureAwait(false);
        await using var _ = dbContext.ConfigureAwait(false);

        var commandContext = CommandContext.GetCurrent();
        var attempt = Interlocked.Increment(ref _executionCount);
        lock (ObservedUuids)
            ObservedUuids.Add(commandContext.Operation.Uuid);

        var scope = DbOperationScope<TestDbContext>.TryGet(commandContext)!;
        if (MustDisposeScopeTwice) {
            scope.CompletionHandlers = scope.CompletionHandlers.Add(_ => {
                Interlocked.Increment(ref _completionCount);
                return Task.CompletedTask;
            });
            await scope.DisposeAsync().ConfigureAwait(false);
            await scope.DisposeAsync().ConfigureAwait(false);
            return attempt;
        }
        if (attempt > RerouteCount)
            return attempt;

        if (MustCommitBeforeReroute)
            await scope.Commit(cancellationToken).ConfigureAwait(false);
        throw RpcRerouteException.MustReroute();
    }
}

[DataContract, MemoryPackable(GenerateType.VersionTolerant), MessagePackObject]
// ReSharper disable once InconsistentNaming
public partial record RerouteDbTester_Run : ICommand<int>;
