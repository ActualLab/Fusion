namespace ActualLab.Tests.Api;

public class ReadOnlyListExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void SerializationTest()
    {
        for (var size = 0; size < 5; size++) {
            var l = MakeList(size);
            l.AssertPassesThroughAllSerializers(ListsEqual, Out);
            l.IndexOf(0).Should().Be(size == 0 ? -1 : 0);
            l.LastIndexOf(0).Should().Be(size == 0 ? -1 : 0);
        }

        return;

        IReadOnlyList<int> MakeList(int count)
            => Enumerable.Range(0, count).ToArray();

        void ListsEqual(IReadOnlyList<int> x, IReadOnlyList<int> v)
            => x.Should().Equal(v);
    }

    [Fact]
    public void WithTest()
    {
        // arrange
        var a = (IReadOnlyList<int>)Enumerable.Range(0, 5).ToArray();
        a.Should().HaveCount(5);

        // act + assert: with
        a.WithOrSkip(0).Should().HaveCount(5);
        a = a.With(6);
        a.Should().HaveCount(6);

        // act + assert: without
        a = a.Without(0);
        a[0].Should().Be(1);
        a.Should().HaveCount(5);

        a = a.Without(-1);
        a.Should().HaveCount(5);

        a = a.Without(item => item > 3);
        a.Should().HaveCount(3);
        a = a.Without((_, index) => index >= 2);
        a.Should().HaveCount(2);

        // act + assert: trim
        a = a.Trim(5);
        a.Should().HaveCount(2);

        a = a.Trim(1);
        a.Should().HaveCount(1);
        a[0].Should().Be(1);
    }

    [Fact]
    public void WithManyTest()
    {
        // arrange
        var a = Enumerable.Range(0, 5).ToArray();
        a.Should().HaveCount(5);

        // act + assert: append
        var b = a.WithMany(6, 7);
        b.Should().HaveCount(7);
        b[0].Should().Be(0);
        b[^1].Should().Be(7);

        // act + assert: prepend
        b = a.WithMany(true, 6, 7);
        b.Should().HaveCount(7);
        b[0].Should().Be(6);
        b[^1].Should().Be(4);
    }

    [Fact]
    public void WithOrReplaceTest()
    {
        // arrange
        var a = (IReadOnlyList<int>)Enumerable.Range(0, 5).ToArray();
        a.Should().HaveCount(5);

        // act + assert
        a.WithOrReplace(6).Should().HaveCount(6);

        a.Should().HaveCount(5);
        a = a.With(6);
        a.Should().HaveCount(6);

        a = a.WithOrReplace(6);
        a.Should().HaveCount(6);

        a = a.WithOrReplace(8);
        a.Should().HaveCount(7);
    }

    [Fact]
    public void WithOrUpdateTest()
    {
        // arrange
        var a = (IReadOnlyList<int>)Enumerable.Range(0, 5).ToArray();
        a.Should().HaveCount(5);

        // act + assert
        a.WithOrUpdate(5, i => i + 100).Should().HaveCount(6);

        a.Should().HaveCount(5);
        a.Should().HaveCount(5);
        a = a.With(5);
        a.Should().HaveCount(6);

        a = a.WithOrUpdate(5, i => i + 2);
        a.Should().HaveCount(6);
        a[5].Should().Be(7);

        a = a.WithOrUpdate(3, i => i + 2);
        a.Should().HaveCount(6);
        a[3].Should().Be(5);
    }

    [Fact]
    public void UpdateTest()
    {
        // arrange
        var a = (IReadOnlyList<int>)Enumerable.Range(0, 5).ToArray();
        a.Should().HaveCount(5);

        // act + assert
        a.WithUpdate(i => i == 5, i => i + 100).Should().BeEquivalentTo([0, 1, 2, 3, 4], o => o.WithStrictOrdering());
        a.WithUpdate(i => i == 4, i => i + 100).Should().BeEquivalentTo([0, 1, 2, 3, 104], o => o.WithStrictOrdering());
        a.WithUpdate(i => i != 5, i => i + 100).Should().BeEquivalentTo([100, 101, 102, 103, 104], o => o.WithStrictOrdering());
        a.Should().BeEquivalentTo([0, 1, 2, 3, 4], o => o.WithStrictOrdering());
    }

    [Fact]
    public void IndexOfShouldUseCustomComparerForLists()
    {
        // arrange
        IReadOnlyList<string> list = new List<string> { "a", "B", "b" };
        var comparer = StringComparer.OrdinalIgnoreCase;

        // act + assert
        list.IndexOf("b", comparer).Should().Be(1);
        list.LastIndexOf("B", comparer).Should().Be(2);
        list.IndexOf("b").Should().Be(2);
        list.LastIndexOf("B").Should().Be(1);
        list.IndexOf("c", comparer).Should().Be(-1);
        list.LastIndexOf("c", comparer).Should().Be(-1);
    }
}
