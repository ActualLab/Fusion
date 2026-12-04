using System.Security.Cryptography;
using ActualLab.Generators;

namespace ActualLab.Tests.Generators;

public class RandomInt32GeneratorTest
{
    [Fact]
    public async Task NextShouldProduceDistinctValuesAcrossThreads()
    {
        // arrange
        var generator = new RandomInt32Generator();

        // act
        var tasks = Enumerable.Range(0, 4)
            .Select(_ => Task.Run(() => Enumerable.Range(0, 500).Select(_ => generator.Next()).ToArray()))
            .ToArray();
        var values = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

        // assert
        // 2000 random int32 values collide with a probability of ~0.05%, so one collision is tolerated
        values.Distinct().Count().Should().BeGreaterThanOrEqualTo(values.Count - 1);
    }

    [Fact]
    public void NextShouldUseProvidedRandomNumberGenerator()
    {
        // arrange
        using var rng = RandomNumberGenerator.Create();
        var generator = new RandomInt32Generator(rng);

        // act
        var values = Enumerable.Range(0, 100).Select(_ => generator.Next()).ToList();

        // assert
        values.Distinct().Count().Should().BeGreaterThan(90);
    }
}
