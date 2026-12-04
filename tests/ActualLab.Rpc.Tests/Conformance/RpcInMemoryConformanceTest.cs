namespace ActualLab.Tests.Conformance;

public class RpcInMemoryConformanceTest(ITestOutputHelper @out)
    : RpcConformanceTestBase(RpcTestTransport.InMemory, @out);
