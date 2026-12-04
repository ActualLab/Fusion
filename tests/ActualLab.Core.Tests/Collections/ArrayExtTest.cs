using System.Numerics;

namespace ActualLab.Tests.Collections;

public class ArrayExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void SortInPlaceTest1()
    {
        var rnd = new Random();
        for (var i = 0; i < 1000; i++) {
            // arrange
            const int itemCount = 20;
            var a = Enumerable.Range(0, itemCount)
                .OrderBy(_ => rnd.NextDouble())
                .ToArrayOfKnownLength(itemCount);
            var b = a.OrderBy(x => x).ToArrayOfKnownLength(itemCount);

            // act + assert: default comparer
            a = a.SortInPlace();
            a.Length.Should().Be(itemCount);
            a.Should().Equal(b);

            // act + assert: explicit comparer
            a = a.SortInPlace(Comparer<int>.Default);
            a.Length.Should().Be(itemCount);
            a.Should().Equal(b);
        }
    }

    [Fact]
    public void SortInPlaceTest2()
    {
        var rnd = new Random();
        for (var i = 0; i < 1000; i++) {
            // arrange
            const int itemCount = 20;
            var a = Enumerable.Range(0, itemCount)
                .Select(i => new Vector2(-i, i))
                .OrderBy(_ => rnd.NextDouble())
                .ToArrayOfKnownLength(itemCount);
            var b = a.OrderBy(x => x.Y).ToArrayOfKnownLength(itemCount);

            // act
            a = a.SortInPlace(x => x.Y);

            // assert
            a.Length.Should().Be(itemCount);
            a.Should().Equal(b);
        }
    }
}
