using ActualLab.Generators;

namespace ActualLab.Tests.Generators;

public class ConcurrentInt64GeneratorTest
{
    [Fact]
    public async Task NextShouldProduceUniqueValuesAcrossThreads()
    {
        // arrange
        var generator = ConcurrentInt64Generator.New(long.MaxValue / 2, 4);

        // act
        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => Enumerable.Range(0, 1000).Select(_ => generator.Next()).ToArray()))
            .ToArray();
        var values = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

        // assert
        values.Should().HaveCount(8000).And.OnlyHaveUniqueItems();
        values.Should().OnlyContain(x => x > long.MaxValue / 2);
    }

    [Fact]
    public void NextWithSameStripeShouldIncreaseByStripeCount()
    {
        // arrange
        var generator = ConcurrentInt64Generator.New(100, 4);

        // act
        var values = Enumerable.Range(0, 3).Select(_ => generator.Next(2)).ToArray();

        // assert
        values.Should().Equal(106L, 110L, 114L);
    }

    [Fact]
    public void DefaultShouldProduceUniqueValues()
    {
        // act
        var values = Enumerable.Range(0, 1000).Select(_ => ConcurrentInt64Generator.Default.Next()).ToList();

        // assert
        values.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void NewShouldRejectNonPowerOf2ConcurrencyLevel()
    {
        // act
        var create = () => ConcurrentInt64Generator.New(0, 3);

        // assert
        create.Should().Throw<ArgumentOutOfRangeException>();
    }
}
