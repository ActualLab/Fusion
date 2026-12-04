namespace ActualLab.Tests.Collections;

public class MutableDictionaryTest
{
    [Fact]
    public void UpdateShouldRaiseChangedOnlyWhenItemsChange()
    {
        // arrange
        var dictionary = new MutableDictionary<string, int>();
        var changeCount = 0;
        dictionary.Changed += () => changeCount++;

        // act
        dictionary.Add("a", 1);
        dictionary["b"] = 2;
        dictionary.Add(KeyValuePair.Create("c", 3));
        var isRemovedMissing = dictionary.Remove("missing");

        // assert
        isRemovedMissing.Should().BeFalse();
        changeCount.Should().Be(3);
        dictionary.Count.Should().Be(3);
        dictionary["b"].Should().Be(2);
        dictionary.ContainsKey("c").Should().BeTrue();
        dictionary.Contains(KeyValuePair.Create("a", 1)).Should().BeTrue();
        dictionary.TryGetValue("a", out var a).Should().BeTrue();
        a.Should().Be(1);
        dictionary.Keys.Should().BeEquivalentTo(["a", "b", "c"]);
        dictionary.Values.Should().BeEquivalentTo([1, 2, 3]);
        dictionary.ToString().Should().Contain("3 item(s)");
    }

    [Fact]
    public void ItemsSnapshotShouldStayUnchangedAfterUpdate()
    {
        // arrange
        var dictionary = new MutableDictionary<string, int>(ImmutableDictionary<string, int>.Empty.Add("a", 1));
        var snapshot = dictionary.Items;

        // act
        dictionary["a"] = 10;
        var isRemovedWithWrongValue = dictionary.Remove(KeyValuePair.Create("a", 999));

        // assert
        isRemovedWithWrongValue.Should().BeFalse();
        snapshot["a"].Should().Be(1);
        dictionary.Items["a"].Should().Be(10);
    }

    [Fact]
    public void ConditionalUpdateShouldRequireExpectedItems()
    {
        // arrange
        var dictionary = new MutableDictionary<string, int>();
        var initial = dictionary.Items;
        var next = initial.Add("x", 1);

        // act
        var isUpdatedWithStale = dictionary.Update(next.Add("y", 2), next);
        var isUpdated = dictionary.Update(next, initial);
        var isUpdatedToSame = dictionary.Update(next);
        var isUpdatedByFunc = dictionary.Update(items => items.SetItem("x", 5));

        // assert
        isUpdatedWithStale.Should().BeFalse();
        isUpdated.Should().BeTrue();
        isUpdatedToSame.Should().BeFalse();
        isUpdatedByFunc.Should().BeTrue();
        dictionary["x"].Should().Be(5);
    }

    [Fact]
    public void ClearAndCopyToShouldWork()
    {
        // arrange
        var dictionary = new MutableDictionary<string, int> { ["a"] = 1, ["b"] = 2 };
        var array = new KeyValuePair<string, int>[3];

        // act
        dictionary.CopyTo(array, 1);
        dictionary.Clear();

        // assert
        array.Skip(1).Select(x => x.Key).Should().BeEquivalentTo(["a", "b"]);
        dictionary.Count.Should().Be(0);
        dictionary.IsReadOnly.Should().BeFalse();
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)dictionary).Keys);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)dictionary).Values);
    }
}
