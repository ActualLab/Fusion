namespace ActualLab.Tests.Rpc;

public class RpcTestHostTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData(RpcTestTransport.InMemory)]
    [InlineData(RpcTestTransport.WebSocket)]
    public async Task ClientShouldCallServerOverEveryTransport(RpcTestTransport transport)
    {
        // arrange
        await using var host = await NewRpcHost(
            h => h.AddService<ITestRpcService, TestRpcService>(),
            new RpcTestHostOptions { Transport = transport });
        var client = host.Client<ITestRpcService>();

        // act
        var result = await client.Div(6, 2);

        // assert
        result.Should().Be(3);
        await host.AssertNoCalls();
    }
}
