using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Fusion.Operations.Reprocessing;
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Fusion.Tests.Extensions;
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

    [Fact]
    public async Task NestedRerouteShouldFailOuterCommand()
    {
        if (MustSkip())
            return;

        // arrange
        var target = (NestedRerouteTarget)Services.GetRequiredService<INestedRerouteTarget>();
        target.RerouteCount = 1;

        // act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Services.Commander().Call(new NestedRerouteOuter_Run(Key: "outer-rerouted")));

        // assert
        error.Message.Should().Contain(nameof(NestedRerouteTarget_Run));
        error.InnerException.Should().BeOfType<RpcRerouteException>();
        target.ExecutionCount.Should().Be(1, "a nested command must not be rerouted");
        (await ReadValue("outer-rerouted")).Should().BeNull("the outer command's operation must be rolled back");
    }

    [Fact]
    public async Task NestedRemoteCommandShouldFailOuterCommand()
    {
        if (MustSkip())
            return;

        // arrange
        var target = (NestedRerouteTarget)Services.GetRequiredService<INestedRerouteTarget>();

        // act
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Services.Commander().Call(new NestedRerouteOuter_Run(Key: "outer-remote", MustCallRemote: true)));

        // assert
        error.Message.Should().Contain(nameof(NestedRemoteTarget_Run));
        target.RemoteExecutionCount.Should().Be(0, "a nested command must not be sent to a remote peer");
        (await ReadValue("outer-remote")).Should().BeNull("the outer command's operation must be rolled back");
    }

    [Fact]
    public async Task OutermostCallFromHandlerShouldBeRerouted()
    {
        if (MustSkip())
            return;

        // arrange
        var target = (NestedRerouteTarget)Services.GetRequiredService<INestedRerouteTarget>();
        target.RerouteCount = 1;

        // act
        await Services.Commander().Call(new NestedRerouteOuter_Run(Key: "outer-own", IsTargetOutermost: true));

        // assert
        target.ExecutionCount.Should().Be(2, "a command called with isOutermost: true runs in its own operation");
        (await ReadValue("outer-own")).Should().NotBeNull();
    }

    private async Task<string?> ReadValue(string key)
    {
        var dbHub = Services.GetRequiredService<DbHub<TestDbContext>>();
        var dbContext = await dbHub.CreateDbContext(CancellationToken.None);
        await using var _ = dbContext.ConfigureAwait(false);
        var entry = await dbContext.KeyValues.FindAsync(key);
        return entry?.Value;
    }

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        if (isClient)
            return;

        var fusion = services.AddFusion();
        fusion.AddDistributedService<IRerouteDbTester, RerouteDbTester>();
        fusion.AddService<INestedRerouteOuter, NestedRerouteOuter>();
        fusion.AddDistributedService<INestedRerouteTarget, NestedRerouteTarget>();
        // A reroute caused by a route change reaches RpcCommandHandler as a cancellation the reprocessor
        // doesn't retry. Thrown by the handler, it would be retried there, so the reprocessor stays out.
        fusion.AddOperationReprocessor(_ => OperationReprocessor.Options.Default with {
            Filter = static (command, context)
                => command is not (RerouteDbTester_Run or NestedRerouteOuter_Run)
                    && OperationReprocessor.Options.DefaultFilter(command, context),
        });
        services.AddSingleton<RpcOutboundCallOptions>(_ => RpcOutboundCallOptions.Default with {
            // NestedRemoteTarget_Run is routed to a remote (loopback) peer, everything else runs locally
            RouterFactory = static methodDef => methodDef.MethodInfo.Name == nameof(INestedRerouteTarget.OnRunRemote)
                ? static _ => RpcRef.Loopback
                : static _ => RpcRef.Local,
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

public interface INestedRerouteOuter : IComputeService
{
    [CommandHandler]
    public Task OnRun(NestedRerouteOuter_Run command, CancellationToken cancellationToken = default);
}

// A local (non-RPC) command that writes to the DB, then runs a distributed command from its handler
public class NestedRerouteOuter(IServiceProvider services) : DbServiceBase<TestDbContext>(services), INestedRerouteOuter
{
    public virtual async Task OnRun(NestedRerouteOuter_Run command, CancellationToken cancellationToken = default)
    {
        var dbContext = await DbHub.CreateOperationDbContext(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false)) {
            dbContext.KeyValues.Add(new DbKeyValue { Key = command.Key, Value = "outer" });
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (command.MustCallRemote)
            await Commander.Call(new NestedRemoteTarget_Run(), cancellationToken).ConfigureAwait(false);
        else
            await Commander
                .Call(new NestedRerouteTarget_Run(), command.IsTargetOutermost, cancellationToken)
                .ConfigureAwait(false);
    }
}

public interface INestedRerouteTarget : IComputeService
{
    [CommandHandler]
    public Task OnRun(NestedRerouteTarget_Run command, CancellationToken cancellationToken = default);
    [CommandHandler]
    public Task OnRunRemote(NestedRemoteTarget_Run command, CancellationToken cancellationToken = default);
}

public class NestedRerouteTarget : INestedRerouteTarget
{
    private int _executionCount;
    private int _remoteExecutionCount;

    public int RerouteCount { get; set; }
    public int ExecutionCount => Volatile.Read(ref _executionCount);
    public int RemoteExecutionCount => Volatile.Read(ref _remoteExecutionCount);

    public virtual Task OnRun(NestedRerouteTarget_Run command, CancellationToken cancellationToken = default)
    {
        var attempt = Interlocked.Increment(ref _executionCount);
        if (attempt <= RerouteCount)
            throw RpcRerouteException.MustReroute();
        return Task.CompletedTask;
    }

    public virtual Task OnRunRemote(NestedRemoteTarget_Run command, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _remoteExecutionCount);
        return Task.CompletedTask;
    }
}

[DataContract, MemoryPackable(GenerateType.VersionTolerant), MessagePackObject]
// ReSharper disable once InconsistentNaming
public partial record NestedRerouteOuter_Run(
    [property: DataMember(Order = 0), MemoryPackOrder(0), Key(0)] string Key,
    [property: DataMember(Order = 1), MemoryPackOrder(1), Key(1)] bool MustCallRemote = false,
    [property: DataMember(Order = 2), MemoryPackOrder(2), Key(2)] bool IsTargetOutermost = false
) : ICommand<Unit>;

[DataContract, MemoryPackable(GenerateType.VersionTolerant), MessagePackObject]
// ReSharper disable once InconsistentNaming
public partial record NestedRerouteTarget_Run : ICommand<Unit>;

[DataContract, MemoryPackable(GenerateType.VersionTolerant), MessagePackObject]
// ReSharper disable once InconsistentNaming
public partial record NestedRemoteTarget_Run : ICommand<Unit>;
