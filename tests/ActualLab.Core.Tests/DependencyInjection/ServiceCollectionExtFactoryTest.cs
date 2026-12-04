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
    public void ReplaceFactoryShouldThrowWhenNoFactoryIsRegistered()
    {
        // arrange
        var missing = new ServiceCollection();
        var instanceOnly = new ServiceCollection().AddSingleton(new TestService("instance"));

        // act
        var missingError = Assert.Throws<KeyNotFoundException>(
            () => missing.ReplaceFactory<TestService>((_, f) => f()));
        var instanceError = Assert.Throws<KeyNotFoundException>(
            () => instanceOnly.ReplaceFactory<TestService>((_, f) => f()));

        // assert
        missingError.Message.Should().Contain("not registered");
        instanceError.Message.Should().Contain("as an instance");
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
}
