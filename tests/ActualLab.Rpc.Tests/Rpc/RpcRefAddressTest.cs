using ActualLab.Rpc;
using ActualLab.Rpc.Internal;

namespace ActualLab.Tests.Rpc;

public class RpcRefAddressTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData("rpc://host")]
    [InlineData("rpc.server://host")]
    [InlineData("rpc.backend.server.msgpack6://host:1")]
    [InlineData("loopback.backend://some/host")]
    [InlineData("local.json5://")]
    [InlineData("none://x")]
    public void ParseShouldRoundTripFormattedAddress(string address)
    {
        // act
        var rpcRef = RpcRefAddress.Parse(address);
        var formatted = RpcRefAddress.Format(rpcRef);

        // assert
        formatted.Should().Be(address);
        rpcRef.Address.Should().Be(address);
        RpcRef.FromAddress(address).Should().Be(rpcRef);
    }

    [Fact]
    public void ParseShouldReadEveryPart()
    {
        // act
        var rpcRef = RpcRefAddress.Parse("loopback.backend.server.json5://host:1");

        // assert
        rpcRef.ConnectionKind.Should().Be(RpcPeerConnectionKind.Loopback);
        rpcRef.IsBackend.Should().BeTrue();
        rpcRef.IsServer.Should().BeTrue();
        rpcRef.WireFormat.Should().Be("json5");
        rpcRef.HostInfo.Should().Be("host:1");
    }

    [Fact]
    public void FormatShouldMatchFactoryMethods()
    {
        // act
        var server = RpcRefAddress.Format(RpcRef.NewServer("h", "json5", isBackend: true));
        var client = RpcRefAddress.Format(RpcRef.NewClient("h", "", connectionKind: RpcPeerConnectionKind.Local));

        // assert
        server.Should().Be("rpc.backend.server.json5://h");
        client.Should().Be("local://h");
    }

    [Theory]
    [InlineData("")]
    [InlineData("rpc")]
    [InlineData("unknown://host")]
    public void InvalidAddressShouldNotParse(string address)
    {
        // act
        var rpcRef = RpcRefAddress.TryParse(address);
        var parse = () => RpcRefAddress.Parse(address);

        // assert
        rpcRef.Should().BeNull();
        parse.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("id");
    }

    [Fact]
    public void TryParseWithoutInitializeShouldReturnUninitializedRef()
    {
        // act
        var rpcRef = RpcRefAddress.TryParse("rpc://host", initialize: false)!;

        // assert
        rpcRef.HostInfo.Should().Be("host");
        rpcRef.Invoking(x => x.Address).Should().Throw<InvalidOperationException>();
    }
}
