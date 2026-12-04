using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class RpcWebSocketLegacyNameTest : RpcTestBase
{
    public VersionSet ClientPeerVersions = RpcDefaults.ApiPeerVersions;

    public RpcWebSocketLegacyNameTest(ITestOutputHelper @out) : base(@out)
        => ExposeBackend = true;

    protected override void ConfigureServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureServices(services, isClient);
        var rpc = services.AddRpc();
        var commander = services.AddCommander();
        if (isClient) {
            rpc.AddClient<ITestRpcService>();
            commander.AddService<ITestRpcService>();
            services.AddSingleton<RpcPeerOptions>(_ => RpcPeerOptions.Default with {
                UseRandomHandshakeIndex = true,
                PeerFactory = (hub, route) => new RpcClientPeer(hub, route, ClientPeerVersions),
            });
        }
        else {
            rpc.AddServer<ITestRpcService, TestRpcService>();
            rpc.AddServer<ITestRpcLegacyService, TestRpcLegacyService>();
            commander.AddService<TestRpcService>();
        }
    }

    [Fact]
    public async Task Test_v0_1()
    {
        // arrange
        ClientPeerVersions = new(RpcDefaults.ApiScope, "v0.1");
        await ResetClientServices();
        await using var _ = await WebHost.Serve();

        var services = ClientServices;
        var client = services.GetRequiredService<ITestRpcService>();
        (await client.Add(1, 1)).Should().Be(2);

        // act
        var version = await client.GetVersion();
        var peer = WebHost.Services.RpcHub().InternalServices.Peers.Values
            .First(x => x.ServerMethodResolver.NextResolver != null);
        var serverMethodResolver = peer.ServerMethodResolver;
        WriteLine(serverMethodResolver.ToString());

        // assert
        serverMethodResolver.MethodByRef!.Count.Should().Be(1);
        version.Should().Be("0.1");
    }

    [Fact]
    public async Task Test_v0_5()
    {
        // arrange
        ClientPeerVersions = new(RpcDefaults.ApiScope, "0.5");
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var services = ClientServices;
        var client = services.GetRequiredService<ITestRpcService>();
        (await client.Add(1, 1)).Should().Be(2);

        // act
        var version = await client.GetVersion();
        var peer = WebHost.Services.RpcHub().InternalServices.Peers.Values
            .First(x => x.ServerMethodResolver.NextResolver != null);
        var serverMethodResolver = peer.ServerMethodResolver;
        WriteLine(serverMethodResolver.ToString());

        // assert
        serverMethodResolver.MethodByRef!.Count.Should().Be(1);
        version.Should().Be("0.5");
    }

    [Fact]
    public async Task Test_v1_0()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var services = ClientServices;
        var client = services.GetRequiredService<ITestRpcService>();
        (await client.Add(1, 1)).Should().Be(2);

        // act
        var version = await client.GetVersion();
        var peer = WebHost.Services.RpcHub().InternalServices.Peers.Values
            .First(x => x.ServerMethodResolver.NextResolver != null);
        var serverMethodResolver = peer.ServerMethodResolver;
        WriteLine(serverMethodResolver.ToString());

        // assert
        serverMethodResolver.MethodByRef!.Count.Should().Be(2);
        version.Should().Be("1.0*");
    }
}
