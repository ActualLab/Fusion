using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ActualLab.Tests.DependencyInjection;

public class ServiceCollectionExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void RemoveAllTest()
    {
        // arrange
        var d0 = ServiceDescriptor.Singleton(new object());
        var d1 = ServiceDescriptor.Singleton(new object());
        var d2 = ServiceDescriptor.Singleton(new object());
        var d3 = ServiceDescriptor.Singleton(new object());
        var services = new ServiceCollection { d1, d2, d3 };

        // act + assert: remove a missing descriptor
        services.RemoveAll(x => x == d0);
        services.Count.Should().Be(3);

        // act + assert: remove the first descriptor
        services.RemoveAll(x => x == d1);
        services.Count.Should().Be(2);
        services[0].Should().Be(d2);
        services[1].Should().Be(d3);

        // act + assert: remove the last descriptor
        services.RemoveAll(x => x == d3);
        services.Count.Should().Be(1);
        services[0].Should().Be(d2);

        // act + assert: remove all descriptors
        services = new ServiceCollection { d1, d2, d3 };
        services.RemoveAll(_ => true);
        services.Count.Should().Be(0);
    }
}
