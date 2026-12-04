using ActualLab.Scalability;

namespace ActualLab.Tests.Scalability;

public class GreedyShardMapBuilderTest
{
    [Theory]
    [InlineData(12, 3)]
    [InlineData(13, 4)]
    [InlineData(5, 7)]
    public void BuildShouldProduceCompleteBalancedMap(int shardCount, int nodeCount)
    {
        // arrange
        var builder = ShardMapBuilder.Greedy;
        var nodes = Enumerable.Range(0, nodeCount).Select(i => (object)$"node-{i}").ToArray();

        // act
        var map = builder.Build(shardCount, nodes);
        var map2 = builder.Build(shardCount, nodes);

        // assert
        map.Should().Equal(map2, "the map must be deterministic");
        map.Should().HaveCount(shardCount).And.OnlyContain(x => x.HasValue && x.Value >= 0 && x.Value < nodeCount);
        var counts = map.GroupBy(x => x!.Value).Select(g => g.Count()).ToArray();
        counts.Length.Should().Be(Math.Min(shardCount, nodeCount));
        (counts.Max() - counts.Min()).Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void BuildShouldReturnUnassignedMapForNoNodes()
    {
        // act
        var noNodesMap = ShardMapBuilder.Greedy.Build(4, []);
        var noShardsMap = ShardMapBuilder.Greedy.Build(0, ["a"]);

        // assert
        noNodesMap.Should().HaveCount(4).And.OnlyContain(x => x == null);
        noShardsMap.Should().BeEmpty();
    }

    [Fact]
    public void BuildShouldUseNodeHashSequenceProvider()
    {
        // arrange
        var builder = ShardMapBuilder.Greedy with {
            NodeHashSequenceProvider = node => Enumerable.Range((string)node == "a" ? 0 : 2, 100),
        };

        // act
        var map = builder.Build(4, ["a", "b"]);

        // assert
        map.Should().Equal(0, 0, 1, 1);
    }
}
