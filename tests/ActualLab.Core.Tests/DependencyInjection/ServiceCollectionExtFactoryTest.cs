namespace ActualLab.Tests.DependencyInjection;

public class ServiceCollectionExtFactoryTest
{
    [Fact]
    public void ReplaceFactoryShouldWrapLastFactoryAndKeepLifetime()
    {
        // arrange
        var services = new ServiceCollection()
            .AddScoped(_ => new TestService("first"))
            .AddScoped(_ => new TestService("last"));

        // act
        services.ReplaceFactory<TestService>((_, factory) => new TestService(factory().Name + "-wrapped"));
        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        // assert
        services[1].Lifetime.Should().Be(ServiceLifetime.Scoped);
        scope.ServiceProvider.GetRequiredService<TestService>().Name.Should().Be("last-wrapped");
        services.Should().HaveCount(2);
    }

    [Fact]
    public void ReplaceFactoryShouldWrapInstanceRegisteredAfterFactory()
    {
        // arrange
        var services = new ServiceCollection()
            .AddSingleton(_ => new TestService("factory"))
            .AddSingleton(new TestService("instance"));

        // act
        services.ReplaceFactory<TestService>((_, factory) => new TestService(factory().Name + "-wrapped"));

        // assert
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TestService>().Name.Should().Be("instance-wrapped");
    }

    [Fact]
    public void ReplaceFactoryShouldWrapImplementationType()
    {
        // arrange
        var services = new ServiceCollection()
            .AddSingleton(new TestService("dependency"))
            .AddTransient<TestDependent>();

        // act
        services.ReplaceFactory<TestDependent>((_, factory) => factory() with { IsWrapped = true });

        // assert
        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<TestDependent>();
        service.Service.Name.Should().Be("dependency");
        service.IsWrapped.Should().BeTrue();
        provider.GetRequiredService<TestDependent>().Should().NotBeSameAs(service);
    }

#if NET8_0_OR_GREATER
    [Fact]
    public void ReplaceFactoryShouldSupportMultipleConstructors()
    {
        // arrange
        var services = new ServiceCollection()
            .AddSingleton(new TestService("dependency"))
            .AddSingleton<TestMultiConstructor>();

        // act
        services.ReplaceFactory<TestMultiConstructor>((_, factory) => factory());

        // assert
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TestMultiConstructor>().Service!.Name.Should().Be("dependency");
    }

    [Fact]
    public void ReplaceFactoryShouldIgnoreKeyedServices()
    {
        // arrange
        var services = new ServiceCollection()
            .AddSingleton(_ => new TestService("regular"))
            .AddKeyedSingleton("key", new TestService("keyed"));

        // act
        services.ReplaceFactory<TestService>((_, factory) => new TestService(factory().Name + "-wrapped"));

        // assert
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TestService>().Name.Should().Be("regular-wrapped");
        provider.GetRequiredKeyedService<TestService>("key").Name.Should().Be("keyed");
    }
#endif

    [Fact]
    public void ReplaceFactoryShouldThrowWhenServiceIsNotRegistered()
    {
        // arrange
        var services = new ServiceCollection();

        // act
        var error = Assert.Throws<KeyNotFoundException>(
            () => services.ReplaceFactory<TestService>((_, f) => f()));

        // assert
        error.Message.Should().Contain("not registered");
    }

    [Fact]
    public void TryAddAliasShouldResolveTargetServiceOnlyWhenAliasIsMissing()
    {
        // arrange
        var existing = new TestService("existing");
        var services = new ServiceCollection()
            .AddSingleton(new TestService("service"))
            .AddSingleton<ITestAlias>(existing);
        var otherServices = new ServiceCollection()
            .AddSingleton(new TestService("service"));

        // act
        services.TryAddAlias<ITestAlias, TestService>();
        otherServices.TryAddAlias(typeof(ITestAlias), typeof(TestService));
        var alias = services.BuildServiceProvider().GetRequiredService<ITestAlias>();
        var otherProvider = otherServices.BuildServiceProvider();

        // assert
        alias.Should().BeSameAs(existing);
        otherProvider.GetRequiredService<ITestAlias>()
            .Should().BeSameAs(otherProvider.GetRequiredService<TestService>());
    }

    // Nested types

    public interface ITestAlias;

    public sealed record TestService(string Name) : ITestAlias;

    public sealed class TestMultiConstructor
    {
        public TestService? Service { get; }

        public TestMultiConstructor() { }

        public TestMultiConstructor(TestService service)
            => Service = service;
    }

    public sealed record TestDependent(TestService Service)
    {
        public bool IsWrapped { get; init; }
    }
}
