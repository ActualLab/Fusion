#if NET7_0_OR_GREATER
using ActualLab.Fusion.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace ActualLab.Fusion.Tests.Server;

public class EndpointRouteBuilderExtTest
{
    [Fact]
    public async Task MapFusionRenderModeEndpointsShouldRegisterBothRoutes()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddRouting();
        services.AddFusion().AddWebServer();
        await using var serviceProvider = services.BuildServiceProvider();
        var endpoints = new TestEndpointRouteBuilder(serviceProvider);

        // act
        var result = endpoints.MapFusionRenderModeEndpoints();

        // assert
        result.Should().BeSameAs(endpoints);
        var routePatterns = endpoints.DataSources
            .SelectMany(x => x.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(x => x.RoutePattern.RawText)
            .ToList();
        routePatterns.Should().BeEquivalentTo("/fusion/renderMode", "/fusion/renderMode/{renderMode}");
    }

    // Nested types

    private sealed class TestEndpointRouteBuilder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = services;
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IApplicationBuilder CreateApplicationBuilder()
            => new ApplicationBuilder(ServiceProvider);
    }
}
#endif
