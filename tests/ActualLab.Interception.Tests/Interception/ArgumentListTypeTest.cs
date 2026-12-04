using ActualLab.Interception;

namespace ActualLab.Tests.Interception;

public class ArgumentListTypeTest
{
    [Fact]
    public void NewShouldCreateListOfMatchingArity()
    {
        // act
        var lists = new[] {
            ArgumentList.New(1),
            ArgumentList.New(1, 2),
            ArgumentList.New(1, 2, 3),
            ArgumentList.New(1, 2, 3, 4),
            ArgumentList.New(1, 2, 3, 4, 5),
            ArgumentList.New(1, 2, 3, 4, 5, 6),
            ArgumentList.New(1, 2, 3, 4, 5, 6, 7),
            ArgumentList.New(1, 2, 3, 4, 5, 6, 7, 8),
            ArgumentList.New(1, 2, 3, 4, 5, 6, 7, 8, 9),
            ArgumentList.New(1, 2, 3, 4, 5, 6, 7, 8, 9, 10),
        };

        // assert
        for (var i = 0; i < lists.Length; i++) {
            var list = lists[i];
            var length = i + 1;
            list.Length.Should().Be(length);
            list.Type.ItemTypes.Should().Equal(Enumerable.Repeat(typeof(int), length));
            list.ToArray().Should().Equal(Enumerable.Range(1, length).Cast<object?>());
        }
    }

    [Fact]
    public void GetInvokerShouldInvokeMethodWithListItems()
    {
        // arrange
        var method = typeof(ArgumentListTypeTest).GetMethod(nameof(Concat))!;
        var type = ArgumentListType.Get(method);
        var list = type.Factory.Invoke();
        list.Set(0, 3);
        list.Set(1, "x");

        // act
        var invoker = ArgumentListType.GetInvoker(method);
        var result = invoker.Invoke(null, list);

        // assert
        type.ItemTypes.Should().Equal(typeof(int), typeof(string));
        ArgumentListType.Get(method).Should().BeSameAs(type);
        ArgumentListType.GetInvoker(method).Should().BeSameAs(invoker);
        result.Should().Be("3x");
    }

    [Fact]
    public void CastItemShouldFallBackToDefaultValueForIncompatibleItems()
    {
        // arrange
        var type = ArgumentListType.Get(false, typeof(int), typeof(string));

        // act
        var compatibleInt = type.CastItem(0, 5);
        var incompatibleInt = type.CastItem(0, "5");
        var nullInt = type.CastItem(0, null);
        var compatibleString = type.CastItem(1, "s");
        var nullString = type.CastItem(1, null);
        var incompatibleString = type.CastItem(1, 5);

        // assert
        compatibleInt.Should().Be(5);
        incompatibleInt.Should().Be(0);
        nullInt.Should().Be(0);
        compatibleString.Should().Be("s");
        nullString.Should().BeNull();
        incompatibleString.Should().BeNull();
    }

    [Theory]
    [InlineData(true, 2, "g")]
    [InlineData(false, 2, "s")]
    [InlineData(true, 6, "g4s2")]
    public void ToStringShouldDescribeGenericAndSimpleParts(bool useGenerics, int length, string expectedSuffix)
    {
        // arrange
        var type = ArgumentListType.Get(useGenerics, Enumerable.Repeat(typeof(int), length).ToArray());

        // act
        var text = type.ToString();

        // assert
        text.Should().EndWith(">]" + expectedSuffix);
        type.GenericItemCount.Should().Be(useGenerics ? Math.Min(length, ArgumentList.MaxGenericItemCount) : 0);
        type.SimpleItemCount.Should().Be(length - type.GenericItemCount);
    }

    public static string Concat(int a, string b)
        => a + b;
}
