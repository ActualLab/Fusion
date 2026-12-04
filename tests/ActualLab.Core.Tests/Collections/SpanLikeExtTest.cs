namespace ActualLab.Tests.Collections;

public class SpanLikeExtTest
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    [InlineData(3, 0)]
    public void GetValueOrDefaultShouldReturnDefaultOutOfRange(int index, int expected)
    {
        // arrange
        int[] array = [1, 2, 3];
        var immutableArray = ImmutableArray.Create(array);
        IReadOnlyList<int> list = array.ToList();

        // act
        int[] results = [
            array.GetValueOrDefault(index),
            new ReadOnlySpan<int>(array).GetValueOrDefault(index),
            immutableArray.GetValueOrDefault(index),
            list.GetValueOrDefault(index),
        ];

        // assert
        results.Should().AllBeEquivalentTo(expected);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(-1, 3)]
    [InlineData(-4, 3)]
    public void GetRingItemShouldWrapIndexInBothDirections(int index, int expected)
    {
        // arrange
        int[] array = [1, 2, 3];
        var immutableArray = ImmutableArray.Create(array);
        IReadOnlyList<int> list = array.ToList();

        // act
        int[] results = [
            array.GetRingItem(index),
            new ReadOnlySpan<int>(array).GetRingItem(index),
            immutableArray.GetRingItem(index),
            list.GetRingItem(index),
        ];

        // assert
        results.Should().AllBeEquivalentTo(expected);
    }
}
