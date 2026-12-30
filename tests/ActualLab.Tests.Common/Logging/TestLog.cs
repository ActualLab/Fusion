using MartinCostello.Logging.XUnit;

namespace ActualLab.Tests;

public sealed record TestLogOptions
{
    public static readonly TestLogOptions Default = new();
    public static readonly TestLogOptions Disabled = new() { IsEnabled = false };

    public bool IsEnabled { get; init; } = true;
    public bool UseDebugLog { get; init; } = true;
    // Category prefixes logged at Debug level; empty means every category
    public string[] Categories { get; init; } = [];
}

/// <summary>
/// The logging setup of test containers: Debug level, xUnit output and (optionally) the debugger output.
/// </summary>
public static class TestLog
{
    public static readonly string[] RpcCategories = [
        "ActualLab.Rpc",
        "ActualLab.Fusion",
        "ActualLab.CommandR",
        "ActualLab.Tests",
        "ActualLab.Tests.Fusion",
    ];
    public static readonly string[] CommanderCategories = ["ActualLab.CommandR", "ActualLab.Tests"];
    public static readonly string[] RedisCategories = ["ActualLab.Redis", "ActualLab.Tests"];

    public static IServiceCollection AddTestLogging(
        this IServiceCollection services, ITestOutputHelper @out, TestLogOptions? options = null)
    {
        options ??= TestLogOptions.Default;
        if (!options.IsEnabled)
            return services;

        services.AddLogging(logging => Configure(logging, @out, options));
        return services;
    }

    public static void Configure(ILoggingBuilder logging, ITestOutputHelper @out, TestLogOptions options)
    {
        var categories = options.Categories;
        var hasCategories = categories.Length != 0;
        Func<string?, LogLevel, bool> filter = hasCategories
            ? (category, level) => level >= LogLevel.Debug
                && category is not null
                && categories.Any(x => category.StartsWith(x, StringComparison.Ordinal))
            : static (_, level) => level >= LogLevel.Debug;

        logging.ClearProviders();
        logging.SetMinimumLevel(LogLevel.Debug);
        if (hasCategories)
            logging.AddFilter(filter);
        if (options.UseDebugLog)
            logging.AddDebug();
        // XUnitLoggerProvider drops everything below Information unless it gets its own filter
        logging.AddProvider(new XUnitLoggerProvider(@out, new XUnitLoggerOptions { Filter = filter }));
    }
}
