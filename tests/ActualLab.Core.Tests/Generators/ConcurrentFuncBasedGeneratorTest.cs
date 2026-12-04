using ActualLab.Generators.Internal;

namespace ActualLab.Tests.Generators;

public class ConcurrentFuncBasedGeneratorTest
{
    [Fact]
    public void NextShouldUseStripeSelectedByMask()
    {
        // arrange
        var generator = new ConcurrentFuncBasedGenerator<string>(i => {
            var count = 0;
            return () => $"{i}:{++count}";
        }, 4);

        // act
        var values = new[] { generator.Next(1), generator.Next(5), generator.Next(2), generator.Next(-1) };

        // assert
        generator.ConcurrencyLevel.Should().Be(4);
        generator.ConcurrencyLevelMask.Should().Be(3);
        values.Should().Equal("1:1", "1:2", "2:1", "3:1");
    }

    [Fact]
    public void ConstructorShouldRejectNonPowerOf2GeneratorCount()
    {
        // arrange
        var generators = Enumerable.Range(0, 3).Select(i => (Func<int>)(() => i)).ToArray();

        // act
        var create = () => new ConcurrentFuncBasedGenerator<int>(generators);

        // assert
        Assert.Throws<ArgumentOutOfRangeException>(create);
    }

    [Fact]
    public void DefaultConcurrencyLevelShouldBePowerOf2()
    {
        // act
        var generator = new ConcurrentFuncBasedGenerator<int>(i => () => i);

        // assert
        generator.ConcurrencyLevel.Should().BePositive();
        Bits.IsPowerOf2((ulong)generator.ConcurrencyLevel).Should().BeTrue();
        generator.Next().Should().BeInRange(0, generator.ConcurrencyLevelMask);
    }
}
