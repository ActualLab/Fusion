using ActualLab.Generators;

namespace ActualLab.Tests.Generators;

public class ConcurrentInt32GeneratorTest
{
    [Fact]
    public async Task NextShouldProduceUniqueValuesAcrossThreads()
    {
        // arrange
        var generator = ConcurrentInt32Generator.New(0, 4);

        // act
        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => Enumerable.Range(0, 1000).Select(_ => generator.Next()).ToArray()))
            .ToArray();
        var values = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

        // assert
        values.Should().HaveCount(8000).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void NextWithSameStripeShouldIncreaseByStripeCount()
    {
        // arrange
        var generator = ConcurrentInt32Generator.New(100, 4);

        // act
        var values = Enumerable.Range(0, 3).Select(_ => generator.Next(1)).ToArray();

        // assert
        values.Should().Equal(105, 109, 113);
    }

    [Fact]
    public void DefaultShouldProduceUniqueValues()
    {
        // act
        var values = Enumerable.Range(0, 1000).Select(_ => ConcurrentInt32Generator.Default.Next()).ToList();

        // assert
        values.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void NewShouldRejectNonPowerOf2ConcurrencyLevel()
    {
        // act
        var create = () => ConcurrentInt32Generator.New(0, 3);

        // assert
        create.Should().Throw<ArgumentOutOfRangeException>();
    }
}
