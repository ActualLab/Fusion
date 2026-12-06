using ActualLab.Interception.Internal;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcSystemCallInvokerTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void EverySystemCallShouldHaveStaticInvoker()
    {
        foreach (var method in typeof(IRpcSystemCalls).GetMethods()) {
            // act
            var invoker = StaticInvokerFactory.TryCreate(method);

            // assert
            invoker.Should().NotBeNull(
                $"clients call {method.Name} without JIT-compiling a DynamicMethod");
        }
    }
}
