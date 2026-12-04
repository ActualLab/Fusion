namespace ActualLab.Tests.Collections;

public class PropertyBagExtTest
{
    [Fact]
    public void ContainsAndTryGetShouldFindItemsByKeyAndType()
    {
        // arrange
        var bag = PropertyBag.Empty.Set("name", "value").KeylessSet(42);

        // act
        var isNameFound = bag.TryGet("name", out var name);
        var isMissingFound = bag.TryGet("missing", out _);
        var isIntFound = bag.KeylessTryGet<int>(out var number);
        var isLongFound = bag.KeylessTryGet<long>(out _);

        // assert
        isNameFound.Should().BeTrue();
        name.Should().Be("value");
        isMissingFound.Should().BeFalse();
        isIntFound.Should().BeTrue();
        number.Should().Be(42);
        isLongFound.Should().BeFalse();
        bag.Contains("name").Should().BeTrue();
        bag.Contains("missing").Should().BeFalse();
        bag.Contains(typeof(int)).Should().BeTrue();
        bag.KeylessContains<int>().Should().BeTrue();
        bag.KeylessContains<long>().Should().BeFalse();
        bag.Get<string>("name").Should().Be("value");
        bag.Get("missing", "default").Should().Be("default");
    }

    [Fact]
    public void MutableBagExtensionsShouldUpdateAndQueryTheBag()
    {
        // arrange
        var bag = PropertyBag.Empty.Set("name", "value").ToMutable();
        var changeCount = 0;
        bag.Changed += () => changeCount++;

        // act
        bag.KeylessSet(42);
        bag.Set("other", "x");
        var isOtherFound = bag.TryGet("other", out var other);
        var isIntFound = bag.KeylessTryGet<int>(out var number);
        var containsIntBeforeRemove = bag.KeylessContains<int>();
        bag.Remove(typeof(int));
        bag.Remove("other");

        // assert
        changeCount.Should().Be(4);
        isOtherFound.Should().BeTrue();
        other.Should().Be("x");
        isIntFound.Should().BeTrue();
        number.Should().Be(42);
        containsIntBeforeRemove.Should().BeTrue();
        bag.KeylessContains<int>().Should().BeFalse();
        bag.Contains(typeof(int)).Should().BeFalse();
        bag.Contains("other").Should().BeFalse();
        bag.Contains("name").Should().BeTrue();
        bag.Get<string>("name").Should().Be("value");
        bag.Get("missing", "default").Should().Be("default");
    }

    [Fact]
    public void TypedTryGetShouldLookUpByTypeOnly()
    {
        // arrange
        var namedBag = PropertyBag.Empty.Set("name", "value");
        var typedBag = namedBag.KeylessSet("typed");

        // act
        var isFoundInNamed = namedBag.KeylessTryGet<string>(out _);
        var isFoundInNamedMutable = namedBag.ToMutable().KeylessTryGet<string>(out _);
        var isFound = typedBag.KeylessTryGet<string>(out var value);
        var isFoundInMutable = typedBag.ToMutable().KeylessTryGet<string>(out var mutableValue);

        // assert
        isFoundInNamed.Should().BeFalse("a string key must not match a lookup by type");
        isFoundInNamedMutable.Should().BeFalse("a string key must not match a lookup by type");
        isFound.Should().BeTrue();
        value.Should().Be("typed");
        isFoundInMutable.Should().BeTrue();
        mutableValue.Should().Be("typed");
    }
}
