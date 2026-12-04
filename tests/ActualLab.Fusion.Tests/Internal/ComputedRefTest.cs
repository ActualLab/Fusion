using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Tests.Internal;

public class ComputedRefTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task TryResolveShouldReturnComputedOnlyWhileItIsRegistered()
    {
        // arrange
        var services = CreateServicesWithComputeService<ComputedRefProbeService>();
        var probeService = services.GetRequiredService<ComputedRefProbeService>();
        var computed = await Computed.Capture(() => probeService.Get(1));
        var computedRef = new ComputedRef(computed);
        var typedComputedRef = new ComputedRef<int>(computed);

        // act
        var resolvedBeforeInvalidation = computedRef.TryResolve();
        var typedResolvedBeforeInvalidation = typedComputedRef.TryResolve();
        computed.Invalidate();
        await probeService.Get(1);
        var resolvedAfterInvalidation = computedRef.TryResolve();
        var typedResolvedAfterInvalidation = typedComputedRef.TryResolve();

        // assert
        computedRef.Input.Should().Be(computed.Input);
        computedRef.Version.Should().Be(computed.Version);
        resolvedBeforeInvalidation.Should().BeSameAs(computed);
        typedResolvedBeforeInvalidation.Should().BeSameAs(computed);
        resolvedAfterInvalidation.Should().BeNull();
        typedResolvedAfterInvalidation.Should().BeNull();
        typedComputedRef.Should().Be(new ComputedRef<int>(computed.Input, computed.Version));
    }

    // Nested types

    public class ComputedRefProbeService : IComputeService
    {
        [ComputeMethod]
        public virtual Task<int> Get(int key)
            => Task.FromResult(key);
    }
}
