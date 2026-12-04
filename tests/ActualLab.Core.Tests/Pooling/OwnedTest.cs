using ActualLab.Pooling;

namespace ActualLab.Tests.Pooling;

public class OwnedTest
{
    [Fact]
    public void DisposeShouldDisposeOwner()
    {
        // arrange
        var owner = new TestDisposable();
        var owned = new Owned<string, TestDisposable>("item", owner);

        // act
        owned.Dispose();

        // assert
        owner.DisposeCount.Should().Be(1);
    }

    [Fact]
    public void DeconstructAndEqualityShouldUseSubjectAndOwner()
    {
        // arrange
        var owner = new TestDisposable();
        var a = new Owned<string, TestDisposable>("item", owner);
        var b = new Owned<string, TestDisposable>("item", owner);
        var c = new Owned<string, TestDisposable>("item", new TestDisposable());

        // act
        var (item, itemOwner) = a;

        // assert
        item.Should().Be("item");
        itemOwner.Should().BeSameAs(owner);
        (a == b).Should().BeTrue();
        (a != c).Should().BeTrue();
        a.Equals((object)b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.ToString().Should().Contain("item");
    }

    // Nested types

    private sealed class TestDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }

        public void Dispose() => DisposeCount++;
    }
}
