using ActualLab.Scalability;

namespace ActualLab.Tests.Scalability;

public class ExplicitShardMapBuilderTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly string[] Nodes = ["node-1", "node-2", "node-3"];

    [Fact]
    public void BuildWithoutAssignmentsShouldReturnFallbackMap()
    {
        // arrange
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev);

        // act
        var result = builder.Build(12, [.. Nodes]);

        // assert
        result.Should().Equal(ShardMapBuilder.Maglev.Build(12, [.. Nodes]));
    }

    [Fact]
    public void AssignedShardShouldMapToRequestedNode()
    {
        // arrange
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev)
            .Assign(0, "node-3")
            .Assign(5, "node-1");

        // act
        var map = new ShardMap<string>(12, Nodes, builder);

        // assert
        map[0].Should().Be("node-3");
        map[5].Should().Be("node-1");
    }

    [Fact]
    public void OtherShardsShouldKeepFallbackResult()
    {
        // arrange
        var fallback = ShardMapBuilder.Maglev.Build(12, [.. Nodes]);
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev).Assign(2, "node-2");

        // act
        var result = builder.Build(12, [.. Nodes]);

        // assert
        for (var i = 0; i < 12; i++) {
            if (i != 2)
                result[i].Should().Be(fallback[i]);
        }
        result[2].Should().Be(1);
    }

    [Fact]
    public void AssignmentToMissingNodeShouldKeepFallbackResult()
    {
        // arrange
        var fallback = ShardMapBuilder.Maglev.Build(12, [.. Nodes]);
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev).Assign(4, "node-42");

        // act
        var result = builder.Build(12, [.. Nodes]);

        // assert
        result.Should().Equal(fallback);
    }

    [Fact]
    public void AssignmentShouldFollowNodeWhenNodeSetChanges()
    {
        // arrange
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev).Assign(7, "node-2");

        // act
        var map3 = new ShardMap<string>(12, Nodes, builder);
        var map2 = new ShardMap<string>(12, ["node-1", "node-2"], builder);
        var map1 = new ShardMap<string>(12, ["node-1", "node-3"], builder);

        // assert
        map3[7].Should().Be("node-2");
        map2[7].Should().Be("node-2");
        map1[7].Should().NotBeNull().And.NotBe("node-2");
    }

    [Fact]
    public void UnassignShouldRestoreFallbackResult()
    {
        // arrange
        var fallback = ShardMapBuilder.Maglev.Build(12, [.. Nodes]);
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev)
            .Assign(1, "node-1")
            .Assign(3, "node-3")
            .Unassign(1)
            .Unassign(3);

        // act
        var result = builder.Build(12, [.. Nodes]);

        // assert
        builder.Assignments.Should().BeEmpty();
        result.Should().Equal(fallback);
    }

    [Fact]
    public void NodeKeyProviderShouldMatchNodesByKey()
    {
        // arrange
        var nodes = new[] { new TestNode("a", 1), new TestNode("b", 2) };
        var builder = new ExplicitShardMapBuilder(ShardMapBuilder.Maglev) {
            NodeKeyProvider = static node => ((TestNode)node).Name,
        }.Assign(3, "b");

        // act
        var map = new ShardMap<TestNode>(8, nodes, builder);

        // assert
        map[3]!.Name.Should().Be("b");
    }

    // Nested types

    private sealed record TestNode(string Name, int Port);
}
