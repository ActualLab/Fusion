using ActualLab.Internal;
using Microsoft.Extensions.Configuration;

// ReSharper disable once CheckNamespace
namespace ActualLab.DependencyInjection;

/// <summary>
/// Extension methods for <see cref="IServiceCollection"/> to register settings
/// bound to <see cref="IConfiguration"/>.
/// </summary>
public static class SettingsServiceCollectionExt
{
    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static IServiceCollection AddSettings<TSettings>(
        this IServiceCollection services,
        bool mustValidate = true)
        where TSettings : class, new()
        => services.AddSingleton<TSettings>(c => {
            var cfg = c.GetRequiredService<IConfiguration>();
            return cfg.GetSettings<TSettings>(mustValidate);
        });

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static IServiceCollection AddSettings<TSettings>(
        this IServiceCollection services,
        string? sectionName,
        bool mustValidate = true)
        where TSettings : class, new()
        => services.AddSingleton<TSettings>(c => {
            var cfg = c.GetRequiredService<IConfiguration>();
            return cfg.GetSettings<TSettings>(sectionName, mustValidate);
        });
}
