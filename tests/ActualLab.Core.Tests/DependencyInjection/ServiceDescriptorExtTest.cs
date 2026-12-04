namespace ActualLab.Tests.DependencyInjection;

public class ServiceDescriptorExtTest
{
    [Fact]
    public void GetImplementationTypeShouldReturnRegisteredType()
    {
        // arrange
        var typeDescriptor = ServiceDescriptor.Singleton<IDisposable, TestService>();
        var instanceDescriptor = ServiceDescriptor.Singleton<IDisposable>(new TestService());

        // act
        var implementationType = typeDescriptor.GetImplementationType();
        var instanceImplementationType = instanceDescriptor.GetImplementationType();

        // assert
        implementationType.Should().Be(typeof(TestService));
        instanceImplementationType.Should().Be(typeof(TestService));
    }

    [Fact]
    public void SetImplementationFactoryShouldReplaceFactory()
    {
        // arrange
        var instance = new TestService();
        var descriptor = ServiceDescriptor.Singleton<IDisposable>(_ => new TestService());
        Func<IServiceProvider, object> newFactory = _ => instance;

        // act
        descriptor.SetImplementationFactory(newFactory);
        IServiceCollection serviceCollection = new ServiceCollection();
        serviceCollection.Add(descriptor);
        var services = serviceCollection.BuildServiceProvider();

        // assert
        descriptor.GetImplementationFactory().Should().BeSameAs(newFactory);
        services.GetRequiredService<IDisposable>().Should().BeSameAs(instance);
    }

    // Nested types

    private sealed class TestService : IDisposable
    {
        public void Dispose() { }
    }
}
