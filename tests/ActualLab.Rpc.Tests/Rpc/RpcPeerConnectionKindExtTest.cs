using ActualLab.Rpc;

namespace ActualLab.Tests.Rpc;

public class RpcPeerConnectionKindExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData(RpcPeerConnectionKind.None, "none")]
    [InlineData(RpcPeerConnectionKind.Remote, "rpc")]
    [InlineData(RpcPeerConnectionKind.Loopback, "loopback")]
    [InlineData(RpcPeerConnectionKind.Local, "local")]
    public void FormatAndTryParseShouldRoundTrip(RpcPeerConnectionKind kind, string expected)
    {
        // act
        var formatted = kind.Format();
        var isParsed = RpcPeerConnectionKindExt.TryParse(formatted.AsSpan(), out var parsed);

        // assert
        formatted.Should().Be(expected);
        isParsed.Should().BeTrue();
        parsed.Should().Be(kind);
    }

    [Fact]
    public void TryParseShouldRejectUnknownValue()
    {
        // act
        var isParsed = RpcPeerConnectionKindExt.TryParse("Remote".AsSpan(), out var parsed);

        // assert
        isParsed.Should().BeFalse();
        parsed.Should().Be(default(RpcPeerConnectionKind));
    }

    [Fact]
    public void FormatShouldRejectUndefinedValue()
    {
        // act
        var format = () => ((RpcPeerConnectionKind)42).Format();

        // assert
        format.Should().Throw<ArgumentOutOfRangeException>();
    }
}
