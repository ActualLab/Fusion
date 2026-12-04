namespace ActualLab.Tests.Collections;

public class ImmutableDictionaryExtTest
{
    [Fact]
    public void SetItemsShouldAddAndOverwrite()
    {
        // arrange
        var source = ImmutableDictionary<string, int>.Empty.Add("a", 1);

        // act
        var result = source.SetItems(("a", 10), ("b", 2));

        // assert
        result.Should().HaveCount(2);
        result["a"].Should().Be(10);
        result["b"].Should().Be(2);
        source["a"].Should().Be(1);
    }
}
