using ActualLab.Scalability;

namespace ActualLab.Tests.Scalability;

public class RendezvousShardMapBuilderTest
{
    [Theory]
    [InlineData(12, 3, 1)]
    [InlineData(13, 4, 1)]
    [InlineData(5, 7, 1)]
    [InlineData(30, 4, 2)]
    public void BuildShouldProduceCompleteMapWithinMaxImbalance(int shardCount, int nodeCount, int maxImbalance)
    {
        // arrange
        var builder = ShardMapBuilder.Rendezvous with { MaxImbalance = maxImbalance };
        var nodes = Enumerable.Range(0, nodeCount).Select(i => (object)$"node-{i}").ToArray();

        // act
        var map = builder.Build(shardCount, nodes);
        var map2 = builder.Build(shardCount, nodes);

        // assert
        map.Should().Equal(map2, "the map must be deterministic");
        map.Should().HaveCount(shardCount).And.OnlyContain(x => x.HasValue && x.Value >= 0 && x.Value < nodeCount);
        var counts = new int[nodeCount];
        foreach (var nodeIndex in map)
            counts[nodeIndex!.Value]++;
        (counts.Max() - counts.Min()).Should().BeLessThanOrEqualTo(maxImbalance);
    }

    [Fact]
    public void BuildShouldReturnUnassignedMapForNoNodes()
    {
        // act
        var noNodesMap = ShardMapBuilder.Rendezvous.Build(4, []);
        var noShardsMap = ShardMapBuilder.Rendezvous.Build(0, ["a"]);

        // assert
        noNodesMap.Should().HaveCount(4).And.OnlyContain(x => x == null);
        noShardsMap.Should().BeEmpty();
    }

    [Fact]
    public void BuildShouldRebalanceSkewedWeights()
    {
        // arrange
        var builder = ShardMapBuilder.Rendezvous with {
            NodeHashSequenceProvider = node => Enumerable.Repeat((string)node == "a" ? -1 : 1, 100),
        };

        // act
        var map = builder.Build(6, ["a", "b", "c"]);

        // assert
        map.GroupBy(x => x).Select(g => g.Count()).Should().AllBeEquivalentTo(2);
    }

    [Fact]
    public void BuildShouldRejectInvalidMaxImbalance()
    {
        // arrange
        var builder = ShardMapBuilder.Rendezvous with { MaxImbalance = 0 };

        // act
        var error = Record.Exception(() => builder.Build(4, ["a"]));

        // assert
        error.Should().BeOfType<ArgumentOutOfRangeException>();
    }
}
