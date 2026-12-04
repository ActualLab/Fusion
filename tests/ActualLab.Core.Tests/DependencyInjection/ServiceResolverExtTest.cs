using ActualLab.Reflection;

namespace ActualLab.Tests.DependencyInjection;

public class ServiceResolverExtTest
{
    [Fact]
    public void ResolverFromTypeShouldUseServiceProvider()
    {
        // arrange
        var services = new ServiceCollection().AddSingleton<TestService>().BuildServiceProvider();
        ServiceResolver resolver = typeof(TestService);
        ServiceResolver missingResolver = typeof(IDisposable);

        // act
        var service = resolver.Resolve(services);
        var tryService = resolver.TryResolve(services);
        var missingService = missingResolver.TryResolve(services);

        // assert
        service.Should().BeSameAs(services.GetRequiredService<TestService>());
        tryService.Should().BeSameAs(service);
        missingService.Should().BeNull();
        resolver.ToString().Should().Be(typeof(TestService).GetName());
        Assert.Throws<InvalidOperationException>(() => missingResolver.Resolve(services));
    }

    [Fact]
    public void ResolverFromFactoryShouldUseFactory()
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        var instance = new TestService();
        var resolver = ServiceResolver.New<TestService>(_ => instance);
        var nullResolver = ServiceResolver.New(typeof(TestService), _ => null!);

        // act
        var service = resolver.Resolve(services);
        var tryService = resolver.TryResolve(services);
        var nullService = nullResolver.TryResolve(services);

        // assert
        service.Should().BeSameAs(instance);
        tryService.Should().BeSameAs(instance);
        nullService.Should().BeNull();
        resolver.ToString().Should().Be("*" + typeof(TestService).GetName());
        Assert.Throws<InvalidOperationException>(() => nullResolver.Resolve(services));
    }

    [Fact]
    public void FactoryResultOfWrongTypeShouldThrow()
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        var resolver = ServiceResolver.New(typeof(TestService), _ => "not a service");

        // act
        var resolveError = Assert.Throws<InvalidOperationException>(() => resolver.Resolve(services));
        var tryResolveError = Assert.Throws<InvalidOperationException>(() => resolver.TryResolve(services));

        // assert
        resolveError.Message.Should().Contain("must be assignable");
        tryResolveError.Message.Should().Contain("must be assignable");
    }

    [Fact]
    public void NullResolverShouldBeHandled()
    {
        // arrange
        var services = new ServiceCollection().BuildServiceProvider();
        ServiceResolver? resolver = null;

        // act
        var service = resolver.TryResolve(services);

        // assert
        service.Should().BeNull();
        Assert.Throws<ArgumentNullException>(() => resolver.Resolve(services));
    }

    // Nested types

    public sealed class TestService;
}
