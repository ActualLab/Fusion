using ActualLab.DependencyInjection;
using ActualLab.IO;
using ActualLab.OS;
using ActualLab.Redis;
using ActualLab.Reflection;

namespace ActualLab.Tests.Redis;

[RequiresRedis]
public class RedisTestBase(ITestOutputHelper @out) : TestBase(@out)
{
    protected bool UseLogging { get; set; } = true;
    protected bool UseDebugLog { get; set; } = true;

    public virtual RedisDb GetRedisDb()
    {
        var services = (IServiceCollection)new ServiceCollection();
        services.AddSingleton<TestServiceProviderTag>();
        services.AddTestLogging(Out, new TestLogOptions {
            IsEnabled = UseLogging,
            UseDebugLog = UseDebugLog,
            Categories = TestLog.RedisCategories,
        });
        services.AddRedisDb("127.0.0.1", GetTestRedisKeyPrefix());

        var c = services.BuildServiceProvider();
        var redisDb = c.GetRequiredService<RedisDb>();
        redisDb.FullKey("").Should().EndWith(RedisDb.DefaultKeyDelimiter);
        return redisDb;
    }
}
