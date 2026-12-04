namespace ActualLab.Tests.Collections;

public class ConcurrentDictionaryExtTest
{
    [Fact]
    public void IncrementAndDecrementShouldCountAndRemoveAtZero()
    {
        // arrange
        var counts = new ConcurrentDictionary<string, int>();

        // act
        var afterFirst = counts.Increment("a");
        var afterSecond = counts.Increment("a");
        var afterFirstDecrement = counts.Decrement("a");
        var afterSecondDecrement = counts.Decrement("a");

        // assert
        afterFirst.Should().Be(1);
        afterSecond.Should().Be(2);
        afterFirstDecrement.Should().Be(1);
        afterSecondDecrement.Should().Be(0);
        counts.ContainsKey("a").Should().BeFalse();
        Assert.Throws<KeyNotFoundException>(() => counts.Decrement("a"));
    }

    [Fact]
    public void IncrementShouldBeAtomicUnderConcurrency()
    {
        // arrange
        var counts = new ConcurrentDictionary<int, int>();

        // act
        Parallel.For(0, 1000, i => counts.Increment(i % 4));

        // assert
        counts.Values.Should().HaveCount(4).And.AllBeEquivalentTo(250);
    }

    [Fact]
    public void TryRemoveShouldRemoveOnlyMatchingValue()
    {
        // arrange
        var dictionary = new ConcurrentDictionary<string, int> { ["a"] = 1 };

        // act
        var isRemovedWrongValue = dictionary.TryRemove("a", 2);
        var isRemoved = dictionary.TryRemove("a", 1);

        // assert
        isRemovedWrongValue.Should().BeFalse();
        isRemoved.Should().BeTrue();
        dictionary.Should().BeEmpty();
    }

    [Fact]
    public void GetOrAddWithLazySlimShouldCallFactoryOnce()
    {
        // arrange
        var callCount = 0;
        var byKey = new ConcurrentDictionary<int, LazySlim<int, string>>();
        var byKeyAndState = new ConcurrentDictionary<int, LazySlim<int, string, string>>();
        var byNothing = new ConcurrentDictionary<int, LazySlim<string>>();
        var byState = new ConcurrentDictionary<int, LazySlim<string, string>>();
        var results = new List<string>();

        // act
        for (var i = 0; i < 2; i++) {
            results.Add(byKey.GetOrAdd(1, k => Track($"k{k}")));
            results.Add(byKeyAndState.GetOrAdd(1, (k, s) => Track($"{s}{k}"), "s"));
            results.Add(byNothing.GetOrAdd(1, () => Track("n")));
            results.Add(byState.GetOrAdd(1, s => Track(s), "s"));
        }

        // assert
        results.Should().Equal("k1", "s1", "n", "s", "k1", "s1", "n", "s");
        callCount.Should().Be(4);
        return;

        string Track(string value) {
            callCount++;
            return value;
        }
    }

    [Fact]
    public void GetOrAddWithLazySlimAwareFactoryShouldPassTheLazy()
    {
        // arrange
        var byKey = new ConcurrentDictionary<int, LazySlim<int, string>>();
        var byKeyAndState = new ConcurrentDictionary<int, LazySlim<int, string, string>>();
        var byNothing = new ConcurrentDictionary<int, LazySlim<string>>();
        var byState = new ConcurrentDictionary<int, LazySlim<string, string>>();

        // act
        var r1 = byKey.GetOrAdd(1, (k, lazy) => lazy is not null ? $"k{k}" : "");
        var r2 = byKeyAndState.GetOrAdd(1, (k, s, lazy) => lazy is not null ? $"{s}{k}" : "", "s");
        var r3 = byNothing.GetOrAdd(1, lazy => lazy is not null ? "n" : "");
        var r4 = byState.GetOrAdd(1, (s, lazy) => lazy is not null ? s : "", "s");

        // assert
        r1.Should().Be("k1");
        r2.Should().Be("s1");
        r3.Should().Be("n");
        r4.Should().Be("s");
        byKey[1].Value.Should().Be("k1");
    }
}
