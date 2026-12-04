namespace ActualLab.Tests.Conformance;

public class RpcLoopbackConformanceTest(ITestOutputHelper @out)
    : RpcConformanceTestBase(RpcTestTransport.Loopback, @out);
