using ActualLab.Fusion.Internal;

namespace ActualLab.Fusion.Tests;

public class ComputedDependenciesTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task CopyDependenciesToShouldAppendDirectDependencies()
    {
        // arrange
        var service = CreateServicesWithComputeService<DiamondService>().GetRequiredService<DiamondService>();
        var top = await Computed.Capture(() => service.Top());
        var left = await Computed.Capture(() => service.Left());
        var right = await Computed.Capture(() => service.Right());
        var other = await Computed.Capture(() => service.Other());
        var buffer = ArrayBuffer<Computed>.Lease(false);
        try {
            buffer.Add(other);

            // act
            ComputedImpl.CopyDependenciesTo(top, ref buffer);

            // assert
            buffer.ToArray().Should().Equal(other, left, right);
        }
        finally {
            buffer.Release();
        }
    }

    [Fact]
    public async Task CopyDependenciesToShouldCopyAllDependenciesOfWideComputed()
    {
        // arrange
        var service = CreateServicesWithComputeService<DiamondService>().GetRequiredService<DiamondService>();
        var wide = await Computed.Capture(() => service.Wide());
        var leaves = new List<Computed>();
        for (var i = 0; i < DiamondService.WideCount; i++) {
            var index = i;
            leaves.Add(await Computed.Capture(() => service.Leaf(index)));
        }
        var buffer = ArrayBuffer<Computed>.Lease(false);
        try {
            // act
            ComputedImpl.CopyDependenciesTo(wide, ref buffer);

            // assert
            buffer.ToArray().Should()
                .HaveCount(leaves.Count)
                .And.OnlyHaveUniqueItems()
                .And.OnlyContain(c => leaves.Contains(c));
        }
        finally {
            buffer.Release();
        }
    }

    [Fact]
    public async Task CopyAllDependenciesToShouldAppendEachTransitiveDependencyOnce()
    {
        // arrange
        var service = CreateServicesWithComputeService<DiamondService>().GetRequiredService<DiamondService>();
        var top = await Computed.Capture(() => service.Top());
        var left = await Computed.Capture(() => service.Left());
        var right = await Computed.Capture(() => service.Right());
        var bottom = await Computed.Capture(() => service.Bottom());
        var other = await Computed.Capture(() => service.Other());
        var buffer = ArrayBuffer<Computed>.Lease(false);
        try {
            buffer.Add(other);

            // act
            ComputedImpl.CopyAllDependenciesTo(top, ref buffer);

            // assert
            buffer.ToArray().Should().Equal(other, left, right, bottom);
        }
        finally {
            buffer.Release();
        }
    }

    [Fact]
    public async Task CopyAllDependenciesToShouldAppendNothingForComputedWithoutDependencies()
    {
        // arrange
        var service = CreateServicesWithComputeService<DiamondService>().GetRequiredService<DiamondService>();
        var bottom = await Computed.Capture(() => service.Bottom());
        var buffer = ArrayBuffer<Computed>.Lease(false);
        try {
            // act
            ComputedImpl.CopyAllDependenciesTo(bottom, ref buffer);

            // assert
            buffer.Count.Should().Be(0);
        }
        finally {
            buffer.Release();
        }
    }

    // Nested types

    public class DiamondService : IComputeService
    {
        public const int WideCount = 5;

        [ComputeMethod]
        public virtual async Task<int> Top()
            => await Left() + await Right();

        [ComputeMethod]
        public virtual async Task<int> Left()
            => await Bottom() + 1;

        [ComputeMethod]
        public virtual async Task<int> Right()
            => await Bottom() + 2;

        [ComputeMethod]
        public virtual Task<int> Bottom()
            => Task.FromResult(1);

        [ComputeMethod]
        public virtual Task<int> Other()
            => Task.FromResult(0);

        [ComputeMethod]
        public virtual async Task<int> Wide()
        {
            var sum = 0;
            for (var i = 0; i < WideCount; i++)
                sum += await Leaf(i);
            return sum;
        }

        [ComputeMethod]
        public virtual Task<int> Leaf(int index)
            => Task.FromResult(index);
    }
}
