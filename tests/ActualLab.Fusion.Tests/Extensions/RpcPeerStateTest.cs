using ActualLab.Fusion.Extensions;

namespace ActualLab.Fusion.Tests.Extensions;

public class RpcPeerStateTest
{
    [Theory]
    [InlineData(RpcPeerStateKind.Connected, true, true, "Connected.")]
    [InlineData(RpcPeerStateKind.JustConnected, true, true, "Just connected.")]
    [InlineData(RpcPeerStateKind.JustDisconnected, false, true, "Just disconnected, reconnecting...")]
    [InlineData(RpcPeerStateKind.Disconnected, false, false, "Reconnecting...")]
    public void KindShouldMapToConnectionFlagsAndDescription(
        RpcPeerStateKind kind, bool isConnected, bool likelyConnected, string description)
    {
        // act
        var state = new RpcPeerState(kind);

        // assert
        state.IsConnected.Should().Be(isConnected);
        state.LikelyConnected.Should().Be(likelyConnected);
        state.GetDescription().Should().Be(description);
        state.GetDescription(useLastError: true).Should().Be(description);
    }

    [Fact]
    public void DisconnectedStateShouldDescribeLastErrorOnlyWhenAsked()
    {
        var reconnectsIn = TimeSpan.FromSeconds(3);

        // act
        var withoutError = new RpcPeerState(RpcPeerStateKind.Disconnected, null, reconnectsIn);
        var withError = new RpcPeerState(
            RpcPeerStateKind.Disconnected, new IOException(" Connection lost "), reconnectsIn);
        var withPunctuatedError = withError with { LastError = new IOException("Connection lost!") };

        // assert
        withoutError.GetDescription(useLastError: true).Should().Be("Disconnected.");
        withError.GetDescription().Should().Be("Disconnected.");
        withError.GetDescription(useLastError: true).Should().Be("Disconnected: Connection lost.");
        withPunctuatedError.GetDescription(useLastError: true).Should().Be("Disconnected: Connection lost!");
    }
}
