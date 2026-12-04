using ActualLab.Testing.Collections;

namespace ActualLab.Fusion.Mesh.Tests;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class NodeRefTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task RemovedNodeShouldFailInFlightAndNewCalls()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: NodeTestSetup.Configure());
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var nodeRef = client.GetNodeRef(b.Id);
        var inFlightCall = client.NodeService().PassGate(b.Id, "g");
        await b.Gates["g"].WhenEntered().WaitAsync(Timeout);
        var oldRoute = nodeRef.Route;

        // act
        await mesh.RemoveNode(b);

        // assert
        await Assert.ThrowsAsync<MeshNodeGoneException>(() => inFlightCall.WaitAsync(Timeout));
        await Assert.ThrowsAsync<MeshNodeGoneException>(() => client.NodeService().GetNodeId(b.Id).WaitAsync(Timeout));
        oldRoute.IsChanged.Should().BeTrue();
        nodeRef.Route.Version.Should().BeGreaterThan(oldRoute.Version);
        nodeRef.Node.Should().BeNull();
    }

    [Fact]
    public async Task NodeRefShouldWorkImmediatelyWhenNodeIdReturns()
    {
        // arrange
        await using var mesh = new TestMesh(configureServices: NodeTestSetup.Configure());
        var a = await mesh.AddNode("a");
        var b = await mesh.AddNode("b");
        var client = await mesh.AddClient();
        var nodeRef = client.GetNodeRef(b.Id);
        (await client.NodeService().GetNodeId(b.Id).WaitAsync(Timeout)).Should().Be("b");
        await mesh.RemoveNode(b);
        await Assert.ThrowsAsync<MeshNodeGoneException>(() => client.NodeService().GetNodeId(b.Id).WaitAsync(Timeout));

        // act
        await mesh.Update(x => x.WithNode(b.MeshNode));
        var result = await client.NodeService().GetNodeId(b.Id).WaitAsync(Timeout);

        // assert
        result.Should().Be("b");
        client.GetNodeRef(b.Id).Should().BeSameAs(nodeRef);
        nodeRef.Node.Should().Be(b.MeshNode);
    }

    [Fact]
    public async Task NodeRefShouldWaitForUnknownNodeInWaitMode()
    {
        // arrange
        await using var mesh = new TestMesh(
            configureServices: NodeTestSetup.Configure(MeshNodeMissingMode.Wait));
        var a = await mesh.AddNode("a");
        var client = await mesh.AddClient();
        var xId = new MeshNodeId("x");

        // act
        var callTask = client.NodeService().GetNodeId(xId);
        await Task.Delay(300);
        var isCompletedBeforeAdd = callTask.IsCompleted;
        await mesh.AddNode("x");
        var result = await callTask.WaitAsync(Timeout);

        // assert
        isCompletedBeforeAdd.Should().BeFalse();
        result.Should().Be("x");
    }

    [Fact]
    public async Task NodeRefShouldTimeOutForUnknownNodeInWaitMode()
    {
        // arrange
        await using var mesh = new TestMesh(
            configureServices: NodeTestSetup.Configure(MeshNodeMissingMode.Wait));
        var a = await mesh.AddNode("a");
        var client = await mesh.AddClient();

        // act
        var error = await Assert.ThrowsAsync<RpcTimeoutException>(
            () => client.NodeService().GetNodeIdWithTimeout(new MeshNodeId("x")).WaitAsync(Timeout));

        // assert
        error.TimeoutKind.Should().Be(RpcTimeoutKind.Connect);
    }
}
