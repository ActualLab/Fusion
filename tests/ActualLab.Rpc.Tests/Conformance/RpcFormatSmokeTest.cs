using ActualLab.Tests.Rpc;

namespace ActualLab.Tests.Conformance;

/// <summary>
/// Runs six <see cref="RpcConformanceTestBase"/> scenarios in-memory over <see cref="RpcTestFormats.Extra"/>,
/// so every format the conformance suite skips in fast mode still runs on every test pass.
/// </summary>
public class RpcFormatSmokeTest(ITestOutputHelper @out) : TestBase(@out)
{
    private RpcInMemoryConformanceTest Scenarios => field ??= new(Out);

    [Theory, MemberData(nameof(RpcTestFormats.Extra), MemberType = typeof(RpcTestFormats))]
    public Task BasicCall(string wireFormat)
        => Scenarios.BasicCall(wireFormat);

    [Theory, MemberData(nameof(RpcTestFormats.Extra), MemberType = typeof(RpcTestFormats))]
    public Task Polymorph(string wireFormat)
        => Scenarios.Polymorph(wireFormat);

    [Theory, MemberData(nameof(RpcTestFormats.Extra), MemberType = typeof(RpcTestFormats))]
    public Task NonPolymorph(string wireFormat)
        => Scenarios.NonPolymorph(wireFormat);

    [Theory, MemberData(nameof(RpcTestFormats.Extra), MemberType = typeof(RpcTestFormats))]
    public Task Stream(string wireFormat)
        => Scenarios.Stream(wireFormat);

    [Theory, MemberData(nameof(RpcTestFormats.Extra), MemberType = typeof(RpcTestFormats))]
    public Task StreamInput(string wireFormat)
        => Scenarios.StreamInput(wireFormat);

    [Theory, MemberData(nameof(RpcTestFormats.Extra), MemberType = typeof(RpcTestFormats))]
    public Task StreamItemSerializationFailure(string wireFormat)
        => Scenarios.StreamItemSerializationFailure(wireFormat);
}
