using ActualLab.Concurrency;

namespace ActualLab.Tests.Concurrency;

public class ConcurrentPoolTest
{
    [Fact]
    public void RentShouldReuseReturnedResource()
    {
        // arrange
        var createCount = 0;
        var pool = new ConcurrentPool<object>(CreateResource, capacity: 4, counterPrecision: 1);

        // act
        var first = pool.Rent();
        var firstResource = first.Resource;
        first.Dispose();
        var second = pool.Rent();

        // assert
        second.Resource.Should().BeSameAs(firstResource);
        createCount.Should().Be(1);
        pool.Capacity.Should().Be(4);
        return;

        object CreateResource() {
            createCount++;
            return new object();
        }
    }

    [Fact]
    public void ReleaseShouldDisposeResourcesBeyondCapacity()
    {
        // arrange
        var pool = new ConcurrentPool<TestResource>(() => new TestResource(), capacity: 2, counterPrecision: 1);
        var leases = Enumerable.Range(0, 3).Select(_ => pool.Rent()).ToList();

        // act
        foreach (var lease in leases)
            lease.Dispose();
        var reused = Enumerable.Range(0, 3).Select(_ => pool.Rent().Resource).ToList();

        // assert
        leases.Count(x => x.Resource.IsDisposed).Should().Be(1);
        reused.Take(2).Should().OnlyContain(x => !x.IsDisposed);
        reused.Take(2).Should().BeSubsetOf(leases.Select(x => x.Resource));
        leases.Select(x => x.Resource).Should().NotContain(reused[2]);
    }

    [Fact]
    public void ConstructorShouldRejectNullFactory()
    {
        // act
        var error = Assert.Throws<ArgumentNullException>(() => new ConcurrentPool<object>(null!));

        // assert
        error.ParamName.Should().Be("itemFactory");
    }

    // Nested types

    private sealed class TestResource : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }
}
