namespace ActualLab.Tests.Conformance;

public class RpcWebSocketConformanceTest(ITestOutputHelper @out)
    : RpcConformanceTestBase(RpcTestTransport.WebSocket, @out);
