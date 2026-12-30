using ActualLab.Interception.Internal;
using ActualLab.Rpc;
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

    // Such a call is exposed via a thread-static RpcInboundContext.Current, which is reset once its handler returns
    [Fact]
    public void EveryNoWaitSystemCallShouldBeSynchronous()
    {
        // arrange
        var map = typeof(RpcSystemCalls).GetInterfaceMap(typeof(IRpcSystemCalls));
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
