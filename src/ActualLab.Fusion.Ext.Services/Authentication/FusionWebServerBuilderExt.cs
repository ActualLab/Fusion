#if !NETSTANDARD

using Microsoft.Extensions.DependencyInjection.Extensions;
using ActualLab.Fusion.Authentication.Endpoints;
using ActualLab.Fusion.Server;
using ActualLab.Fusion.Server.Endpoints;

namespace ActualLab.Fusion.Authentication;

/// <summary>
/// Extension methods for <see cref="FusionWebServerBuilder"/> to register
/// authentication endpoints and server auth helpers.
/// </summary>
public static class FusionWebServerBuilderExt
{
    public static FusionWebServerBuilder AddAuthEndpoints(this FusionWebServerBuilder fusionWebServer)
    {
        var services = fusionWebServer.Services;
        // TryAdd: AddAuthControllers calls this method too, and it must not reset the configured options
        services.TryAddSingleton(_ => ServerAuthHelper.Options.Default);
        services.TryAddScoped(c => new ServerAuthHelper(c.GetRequiredService<ServerAuthHelper.Options>(), c));
        services.TryAddSingleton(_ => AuthEndpoints.Options.Default);
        services.TryAddSingleton(c => new AuthEndpoints(
            c.GetRequiredService<AuthEndpoints.Options>(),
            c.GetRequiredService<RedirectUrlHelper>()));
        return fusionWebServer;
    }

    public static FusionWebServerBuilder ConfigureServerAuthHelper(
        this FusionWebServerBuilder fusionWebServer,
        Func<IServiceProvider, ServerAuthHelper.Options> optionsFactory)
    {
        fusionWebServer.Services.AddSingleton(optionsFactory);
        return fusionWebServer;
    }

    public static FusionWebServerBuilder ConfigureAuthEndpoint(
        this FusionWebServerBuilder fusionWebServer,
        Func<IServiceProvider, AuthEndpoints.Options> optionsFactory)
    {
        fusionWebServer.Services.AddSingleton(optionsFactory);
        return fusionWebServer;
    }
}

#endif
