using ActualLab.Fusion.Client.Internal;
using ActualLab.Interception.Internal;
using ActualLab.Rpc;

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

    // Such a call is exposed via a thread-static RpcInboundContext.Current, which is reset once its handler returns
    [Fact]
    public void EveryNoWaitComputeSystemCallShouldBeSynchronous()
    {
        // arrange
        var map = typeof(RpcComputeSystemCalls).GetInterfaceMap(typeof(IRpcComputeSystemCalls));
        var handlers = map.InterfaceMethods.Zip(map.TargetMethods, (method, handler) => (method, handler))
            .Where(x => x.method.ReturnType == typeof(Task<RpcNoWait>))
            .Select(x => x.handler)
            .ToList();

        // act
        var asyncHandlers = handlers.Where(x => x.IsDefined(typeof(AsyncStateMachineAttribute), false));

        // assert
        handlers.Should().NotBeEmpty();
        asyncHandlers.Should().BeEmpty();
    }
}
