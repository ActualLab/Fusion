using ActualLab.Redis;

namespace ActualLab.Tests.Redis;

public class RedisPubSubTest(ITestOutputHelper @out) : RedisTestBase(@out)
{
    [SkipOnGitHubFact]
    public async Task BasicTest()
    {
        // arrange
        var sw = new Stopwatch();
        sw.Start();
        var pub1 = GetRedisDb().GetPub<string>("pub-1");
        var pub2 = GetRedisDb().GetPub<string>("pub-2");
        var sub = GetRedisDb().GetTaskSub<string>("pub-*");
        await using var _ = sub.ConfigureAwait(false);

        // act: first message
        await sub.WhenSubscribed!.ConfigureAwait(false);
        WriteLine($"{sw.ElapsedMilliseconds}: <- 1");
        var messageTask = sub.NextMessage();
        await pub1.Publish("1");
        WriteLine($"{sw.ElapsedMilliseconds}: -> {await messageTask}");

        // act: second message
        WriteLine($"{sw.ElapsedMilliseconds}: <- 2");
        messageTask = sub.NextMessage();
        await pub2.Publish("2");
        WriteLine($"{sw.ElapsedMilliseconds}: -> {await messageTask}");
    }
}
