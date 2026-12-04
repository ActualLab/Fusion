namespace ActualLab.Tests;

public class KeyValuePairExtTest
{
    [Fact]
    public void TupleShouldConvertToPairAndDeconstructBack()
    {
        // arrange
        var tuple = (Key: "a", Value: 1);

        // act
        var pair = tuple.ToKeyValuePair();
        KeyValuePairExt.Deconstruct(pair, out var key, out var value);

        // assert
        pair.Should().Be(new KeyValuePair<string, int>("a", 1));
        key.Should().Be("a");
        value.Should().Be(1);
    }
}
