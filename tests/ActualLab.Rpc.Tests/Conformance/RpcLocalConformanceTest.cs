using ActualLab.Tests.Rpc;

namespace ActualLab.Tests.Conformance;

public class RpcLocalConformanceTest(ITestOutputHelper @out)
    : RpcConformanceTestBase(RpcTestTransport.Local, @out)
{
    [Theory(Skip = "Local calls invoke the server instance directly: stream items are never serialized")]
    [MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public override Task StreamItemSerializationFailure(string wireFormat)
        => base.StreamItemSerializationFailure(wireFormat);

    [Theory(Skip = "Local calls invoke the server instance directly: there's no inbound endpoint lookup to fail")]
    [MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public override Task EndpointNotFound(string wireFormat)
        => base.EndpointNotFound(wireFormat);
}
