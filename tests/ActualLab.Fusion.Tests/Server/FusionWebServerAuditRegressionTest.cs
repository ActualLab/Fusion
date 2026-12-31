#if !NETFRAMEWORK
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Authentication.Controllers;
using ActualLab.Fusion.Authentication.Endpoints;
using ActualLab.Fusion.Blazor;
using ActualLab.Fusion.Server;
using ActualLab.Fusion.Server.Endpoints;
using ActualLab.Fusion.Server.Middlewares;
using ActualLab.Testing.Collections;
using Microsoft.AspNetCore.Http;

namespace ActualLab.Fusion.Tests.Server;

// Must not run in parallel with other tests: it changes RenderModeDef.Default, which is static
[Regression, Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class FusionWebServerAuditRegressionTest
{
    [Fact]
    public void AddAuthControllersShouldRegisterAuthControllerDependencies()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddWebServer().AddMvc().AddAuthControllers();
        using var provider = services.BuildServiceProvider();

        // act
        var controller = ActivatorUtilities.CreateInstance<AuthController>(provider);

        // assert
        controller.Should().NotBeNull();
    }

    [Fact]
    public void AddAuthControllersShouldKeepConfiguredOptions()
    {
        // arrange
        var authEndpointsOptions = new AuthEndpoints.Options();
        var serverAuthHelperOptions = new ServerAuthHelper.Options();
        var services = new ServiceCollection();
        var webServer = services.AddFusion().AddWebServer().AddAuthEndpoints();
        webServer.ConfigureAuthEndpoint(_ => authEndpointsOptions);
        webServer.ConfigureServerAuthHelper(_ => serverAuthHelperOptions);

        // act
        webServer.AddMvc().AddAuthControllers();

        // assert
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<AuthEndpoints.Options>().Should().BeSameAs(authEndpointsOptions);
        provider.GetRequiredService<ServerAuthHelper.Options>().Should().BeSameAs(serverAuthHelperOptions);
    }

    [Fact]
    public async Task RenderModeEndpointShouldSupportDefaultMissingFromAll()
    {
        // arrange
        var oldDefault = RenderModeDef.Default;
        var customDefault = oldDefault with { Key = "custom" };
        var context = new DefaultHttpContext();
        context.Request.Headers["Cookie"] = RenderModeEndpoint.Cookie.Name + "=w";

        // act
        try {
            RenderModeDef.Default = customDefault;
            await new RenderModeEndpoint().Invoke(context, "unknown");
        }
        finally {
            RenderModeDef.Default = oldDefault;
        }

        // assert
        context.Response.Headers["Set-Cookie"].ToString()
            .Should().StartWith(RenderModeEndpoint.Cookie.Name + "=custom");
    }

    [Theory]
    [InlineData("Tenant1.Example.COM", "Tenant1")]
    [InlineData("tenant1.example.com", "tenant1")]
    [InlineData("example.com", "")]
    [InlineData("tenant1.other.com", "")]
    public void SubdomainExtractorShouldIgnoreHostCase(string host, string expected)
    {
        // arrange
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString(host);

        // act
        var subdomain = HttpContextExtractors.Subdomain(".example.com").Invoke(context);

        // assert
        subdomain.Should().Be(expected);
    }
}
#endif
