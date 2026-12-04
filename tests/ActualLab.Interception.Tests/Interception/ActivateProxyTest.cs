using ActualLab.Interception;
using ActualLab.Interception.Internal;
using ActualLab.Tests.Interception.Interceptors;

namespace ActualLab.Tests.Interception;

public interface IActivateProxyTestService : IRequiresFullProxy
{
    public int Add(int a, int b);
    public Task<int> AddAsync(int a, int b);
}

public sealed class ActivateProxyTestService : IActivateProxyTestService
{
    public int Add(int a, int b) => a + b;
    public Task<int> AddAsync(int a, int b) => Task.FromResult(a + b);
}

public class ActivateProxyTest
{
    [Fact]
    public async Task ActivateProxyShouldBindInterceptorAndTarget()
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        var interceptor = new PassThroughInterceptor(new(), services);
        var target = new ActivateProxyTestService();

        // act
        var proxy = services.ActivateProxy(typeof(IActivateProxyTestService), interceptor, target);
        var service = (IActivateProxyTestService)proxy;
        var sum = service.Add(2, 3);
        var asyncSum = await service.AddAsync(4, 5);

        // assert
        ((InterfaceProxy)proxy).ProxyTarget.Should().BeSameAs(target);
        proxy.Binding.Interceptor.Should().BeSameAs(interceptor);
        proxy.Binding.Should().BeSameAs(interceptor.GetBinding(proxy.MethodTable));
        proxy.Binding.ToString().Should().Be($"InterceptorBinding({interceptor} -> {proxy.MethodTable})");
        sum.Should().Be(5);
        asyncSum.Should().Be(9);
    }

    [Fact]
    public async Task ActivateProxyWithoutTargetShouldUseInterceptorResults()
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        var interceptor = new DefaultResultInterceptor(new(), services);

        // act
        var proxy = services.ActivateProxy(typeof(IActivateProxyTestService), interceptor);
        var service = (IActivateProxyTestService)proxy;
        var sum = service.Add(2, 3);
        var asyncSum = await service.AddAsync(4, 5);

        // assert
        ((InterfaceProxy)proxy).ProxyTarget.Should().BeNull();
        sum.Should().Be(0);
        asyncSum.Should().Be(0);
    }
}
