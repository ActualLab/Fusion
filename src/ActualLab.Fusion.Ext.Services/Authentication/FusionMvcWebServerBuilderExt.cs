#if !NETSTANDARD

using ActualLab.Fusion.Authentication.Controllers;
using ActualLab.Fusion.Server;

namespace ActualLab.Fusion.Authentication;

/// <summary>
/// Extension methods for <see cref="FusionMvcWebServerBuilder"/> to register
/// MVC-based authentication controllers.
/// </summary>
public static class FusionMvcWebServerBuilderExt
{
    public static FusionMvcWebServerBuilder AddAuthControllers(this FusionMvcWebServerBuilder fusionMvcWebServer)
    {
        // AuthController requires ServerAuthHelper and AuthEndpoints
        fusionMvcWebServer.FusionWebServer.AddAuthEndpoints();
        fusionMvcWebServer.Services.AddControllers().AddApplicationPart(typeof(AuthController).Assembly);
        return fusionMvcWebServer;
    }
}

#endif
