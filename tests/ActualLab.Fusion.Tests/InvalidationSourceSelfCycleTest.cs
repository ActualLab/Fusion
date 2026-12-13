using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Tests;

[Regression]
public class InvalidationSourceSelfCycleTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task OriginShouldTerminateWhenADependantRegistersAnAlreadyInvalidatedDependency()
    {
        // arrange
        var services = CreateServices();
        var oldMode = Invalidation.TrackingMode;
        try {
            Invalidation.TrackingMode = InvalidationTrackingMode.WholeChain;

            var dependencySource = new ComputedSource<int>(services, static (_, ct) => Task.FromResult(42));
            var dependency = await dependencySource.Computed.Update();
            dependency.IsConsistent().Should().BeTrue();
            dependency.Invalidate(immediately: true, new InvalidationSource("<TestRepro>"));
            dependency.IsInvalidated().Should().BeTrue();

            var gate = TaskCompletionSourceExt.New<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var dependantSource = new ComputedSource<int>(services, async (_, ct) => {
                await gate.Task;
                return 7;
            });
            var produceTask = dependantSource.Computed.Update();

            // The dependency registration below must happen while the dependant is still computing
            Computed? dependant = null;
            var deadline = Moment.CpuNow + TimeSpan.FromSeconds(5);
            while (true) {
                dependant = dependantSource.Computed;
                if (dependant.ConsistencyState.IsComputing())
                    break;
                if (Moment.CpuNow > deadline)
                    throw new TimeoutException("The dependant's computation never reached the Computing state");

                await Task.Delay(10);
            }

            // act
            ComputedImpl.AddDependency(dependant, dependency);

            // The pending-invalidation flag set by AddDependency makes the computation skip
            // Consistent and land directly in Invalidated
            gate.SetResult(true);
            var produced = await produceTask;

            // assert
            produced.ConsistencyState.IsInvalidated().Should().BeTrue();

            var originTask = Task.Run(() => produced.GetInvalidationOrigin());
            var isTerminated = originTask.Wait(TimeSpan.FromSeconds(5));
            isTerminated.Should().BeTrue(
                "GetInvalidationOrigin() must terminate; it spins forever when the "
                + "invalidation source chain contains a self-cycle");

            produced.InvalidationSource.Value.Should().Be(
                dependency, "the invalidated dependency is the source of the dependant's invalidation");
        }
        finally {
            Invalidation.TrackingMode = oldMode;
        }
    }
}
