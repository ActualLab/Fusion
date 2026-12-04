#if NET5_0_OR_GREATER
namespace ActualLab.Tests.Conformance;

public class RpcHttpConformanceTest(ITestOutputHelper @out)
    : RpcConformanceTestBase(RpcTestTransport.Http, @out);
#endif
