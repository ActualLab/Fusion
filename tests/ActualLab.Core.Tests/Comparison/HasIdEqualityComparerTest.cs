using ActualLab.Comparison;

namespace ActualLab.Tests.Comparison;

public class HasIdEqualityComparerTest
{
    [Fact]
    public void ComparerShouldCompareById()
    {
        // arrange
        var comparer = (HasIdEqualityComparer<int>)HasIdEqualityComparer<int>.Instance;
        var a1 = new Item(1, "a");
        var a2 = new Item(1, "b");
        var b = new Item(2, "a");

        // act
        var results = new[] {
            comparer.Equals(a1, a2),
            comparer.Equals(a1, a1),
            comparer.Equals(null, null),
            comparer.Equals(a1, b),
            comparer.Equals(a1, null),
            comparer.Equals(null, a1),
        };

        // assert
        results.Should().Equal(true, true, true, false, false, false);
        comparer.GetHashCode(a1).Should().Be(comparer.GetHashCode(a2));
        comparer.GetHashCode(null).Should().Be(0);
    }

    [Fact]
    public void ComparerShouldDeduplicateByIdInHashSet()
    {
        // act
        var set = new HashSet<IHasId<int>>(HasIdEqualityComparer<int>.Instance) {
            new Item(1, "a"),
            new Item(1, "b"),
            new Item(2, "c"),
        };

        // assert
        set.Select(x => x.Id).Should().BeEquivalentTo([1, 2]);
    }

    // Nested types

    private sealed record Item(int Id, string Name) : IHasId<int>;
}
