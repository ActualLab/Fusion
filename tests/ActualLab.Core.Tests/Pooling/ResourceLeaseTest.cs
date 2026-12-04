using ActualLab.Pooling;

namespace ActualLab.Tests.Pooling;

public class ResourceLeaseTest
{
    [Fact]
    public void DisposeShouldReturnResourceToReleaser()
    {
        // arrange
        var releaser = new TestReleaser(isAccepting: true);
        var resource = new TestResource();
        var lease = new ResourceLease<TestResource>(resource, releaser);

        // act
        lease.Dispose();

        // assert
        releaser.Released.Should().Equal(resource);
        resource.IsDisposed.Should().BeFalse();
    }

    [Fact]
    public void DisposeShouldDisposeResourceRejectedByReleaser()
    {
        // arrange
        var releaser = new TestReleaser(isAccepting: false);
        var resource = new TestResource();
        var lease = new ResourceLease<TestResource>(resource, releaser);

        // act
        lease.Dispose();

        // assert
        releaser.Released.Should().Equal(resource);
        resource.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public void EqualityShouldUseResourceAndReleaserIdentity()
    {
        // arrange
        var releaser = new TestReleaser(isAccepting: true);
        var resource = new TestResource();

        // act
        var a = new ResourceLease<TestResource>(resource, releaser);
        var b = new ResourceLease<TestResource>(resource, releaser);
        var c = new ResourceLease<TestResource>(resource, new TestReleaser(isAccepting: true));

        // assert
        a.Resource.Should().BeSameAs(resource);
        (a == b).Should().BeTrue();
        (a != c).Should().BeTrue();
        a.Equals((object)b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.ToString().Should().Contain(nameof(TestResource));
    }

    // Nested types

    private sealed class TestResource : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
        public override string ToString() => nameof(TestResource);
    }

    private sealed class TestReleaser(bool isAccepting) : IResourceReleaser<TestResource>
    {
        public List<TestResource> Released { get; } = [];

        public bool Release(TestResource resource)
        {
            Released.Add(resource);
            return isAccepting;
        }
    }
}
