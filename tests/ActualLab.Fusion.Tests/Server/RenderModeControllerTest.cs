#if !NETFRAMEWORK
using ActualLab.Fusion.Server;
using ActualLab.Fusion.Server.Controllers;
using ActualLab.Fusion.Server.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ActualLab.Fusion.Tests.Server;

public class RenderModeControllerTest
{
    [Fact]
    public async Task InvokeShouldSetRenderModeCookieAndRedirect()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddWebServer();
        await using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };
        var controller = new RenderModeController(serviceProvider.GetRequiredService<RenderModeEndpoint>()) {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        // act
        var result = await controller.Invoke("w", "/page");

        // assert
        result.Should().BeOfType<RedirectResult>().Which.Url.Should().Be("/page");
        httpContext.Response.Headers["Set-Cookie"].ToString()
            .Should().StartWith(RenderModeEndpoint.Cookie.Name + "=w");
    }

    [Fact]
    public async Task InvokeShouldNotResetCookieForCurrentRenderMode()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddFusion().AddWebServer();
        await using var serviceProvider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = serviceProvider };
        httpContext.Request.Headers["Cookie"] = RenderModeEndpoint.Cookie.Name + "=w";
        var controller = new RenderModeController(serviceProvider.GetRequiredService<RenderModeEndpoint>()) {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        // act
        var result = await controller.Invoke("w");

        // assert
        result.Should().BeOfType<RedirectResult>().Which.Url.Should().Be("~/");
        httpContext.Response.Headers.ContainsKey("Set-Cookie").Should().BeFalse();
    }
}
#endif
