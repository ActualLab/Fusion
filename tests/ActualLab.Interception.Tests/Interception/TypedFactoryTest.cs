using ActualLab.Interception;

namespace ActualLab.Tests.Interception;

public interface ITestTypedFactory : IRequiresFullProxy
{
    public TestFactoryClass CreateTestClass(int int32);
}

public class TestFactoryClass(IServiceProvider services, int int32)
{
    public IServiceProvider Services { get; } = services;
    public int Int32 { get; } = int32;
}

public class TypedFactoryTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void BasicTest()
    {
        // arrange
        var services = new ServiceCollection()
            .UseTypedFactories()
            .AddTypedFactory<ITestTypedFactory>()
            .BuildServiceProvider(new ServiceProviderOptions() { ValidateScopes = true });

        // act
        var factory = services.GetRequiredService<ITestTypedFactory>();
        var x = factory.CreateTestClass(7);
        var y = factory.CreateTestClass(8);

        // assert
        x.Int32.Should().Be(7);
        y.Int32.Should().Be(8);
        y.Services.Should().BeSameAs(x.Services);
    }

    [Fact]
    public void ScopedTest()
    {
        // arrange
        var services = new ServiceCollection()
            .UseTypedFactories()
            .AddTypedFactory<ITestTypedFactory>(ServiceLifetime.Scoped)
            .BuildServiceProvider();

        // act: resolve from the root provider
        var factory = services.GetRequiredService<ITestTypedFactory>();
        var x = factory.CreateTestClass(7);

        // assert
        x.Int32.Should().Be(7);

        // act: resolve from the first scope
        using var c1 = services.CreateScope();
        var x1 = c1.ServiceProvider.GetRequiredService<ITestTypedFactory>().CreateTestClass(1);

        // assert
        x1.Int32.Should().Be(1);
        x1.Services.Should().BeSameAs(c1);

        // act: resolve from the second scope
        using var c2 = services.CreateScope();
        var x2 = c2.ServiceProvider.GetRequiredService<ITestTypedFactory>().CreateTestClass(2);

        // assert
        x2.Int32.Should().Be(2);
        x2.Services.Should().BeSameAs(c2);

        // assert: every instance is distinct
        x1.Should().NotBeSameAs(x);
        x2.Should().NotBeSameAs(x);
        x2.Should().NotBeSameAs(x1);
    }
}
