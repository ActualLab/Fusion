using ActualLab.Fusion.Client.Internal;
using ActualLab.Interception.Internal;

namespace ActualLab.Fusion.Tests.Rpc;

public class RpcComputeSystemCallInvokerTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public void EveryComputeSystemCallShouldHaveStaticInvoker()
    {
        foreach (var method in typeof(IRpcComputeSystemCalls).GetMethods()) {
            // act
            var invoker = StaticInvokerFactory.TryCreate(method);

            // assert
            invoker.Should().NotBeNull(
                $"clients call {method.Name} without JIT-compiling a DynamicMethod");
        }
    }
}
