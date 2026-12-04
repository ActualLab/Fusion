using ActualLab.Generators;

namespace ActualLab.Tests.Generators;

public class GuidUuidGeneratorTest
{
    [Fact]
    public void NextShouldProduceUniqueGuidStrings()
    {
        // act
        var values = Enumerable.Range(0, 1000).Select(_ => GuidUuidGenerator.Instance.Next()).ToList();

        // assert
        values.Should().OnlyHaveUniqueItems();
        foreach (var value in values) {
            Guid.TryParseExact(value, "d", out var guid).Should().BeTrue();
            guid.ToString("d").Should().Be(value);
        }
    }
}
