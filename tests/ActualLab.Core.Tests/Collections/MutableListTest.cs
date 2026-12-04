namespace ActualLab.Tests.Collections;

public class MutableListTest
{
    [Fact]
    public void UpdateShouldRaiseChangedOnlyWhenItemsChange()
    {
        // arrange
        var list = new MutableList<string>();
        var changeCount = 0;
        list.Changed += () => changeCount++;

        // act
        list.Add("a");
        list.Add("c");
        list.Insert(1, "b");
        list[2] = "C";
        var isRemovedMissing = list.Remove("missing");

        // assert
        isRemovedMissing.Should().BeFalse();
        changeCount.Should().Be(4);
        list.Should().Equal("a", "b", "C");
        list.Count.Should().Be(3);
        list[1].Should().Be("b");
        list.IndexOf("b").Should().Be(1);
        list.Contains("C").Should().BeTrue();
        list.ToString().Should().Contain("3 item(s)");
    }

    [Fact]
    public void ItemsSnapshotShouldStayUnchangedAfterUpdate()
    {
        // arrange
        var list = new MutableList<int>(ImmutableList.Create(1, 2, 3));
        var snapshot = list.Items;

        // act
        list.RemoveAt(0);
        var isRemoved = list.Remove(3);

        // assert
        isRemoved.Should().BeTrue();
        snapshot.Should().Equal(1, 2, 3);
        list.Items.Should().Equal(2);
    }

    [Fact]
    public void ConditionalUpdateShouldRequireExpectedItems()
    {
        // arrange
        var list = new MutableList<int>();
        var initial = list.Items;
        var next = initial.Add(1);

        // act
        var isUpdatedWithStale = list.Update(next.Add(2), next);
        var isUpdated = list.Update(next, initial);
        var isUpdatedToSame = list.Update(next);
        var isUpdatedByFunc = list.Update(items => items.Add(2));
        var isUpdatedByNoOpFunc = list.Update(items => items);

        // assert
        isUpdatedWithStale.Should().BeFalse();
        isUpdated.Should().BeTrue();
        isUpdatedToSame.Should().BeFalse();
        isUpdatedByFunc.Should().BeTrue();
        isUpdatedByNoOpFunc.Should().BeFalse();
        list.Items.Should().Equal(1, 2);
    }

    [Fact]
    public void ClearAndCopyToShouldWork()
    {
        // arrange
        var list = new MutableList<int> { Items = ImmutableList.Create(1, 2) };
        var array = new int[3];

        // act
        list.CopyTo(array, 1);
        list.Clear();

        // assert
        array.Should().Equal(0, 1, 2);
        list.Count.Should().Be(0);
        list.IsReadOnly.Should().BeFalse();
    }
}
