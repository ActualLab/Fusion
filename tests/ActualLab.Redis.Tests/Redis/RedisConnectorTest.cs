using ActualLab.Redis;
using StackExchange.Redis;

namespace ActualLab.Tests.Redis;

public class RedisConnectorTest(ITestOutputHelper @out) : RedisTestBase(@out)
{
    [Fact]
    public async Task ShouldRetryUntilFirstConnectSucceeds()
    {
        // arrange
        var multiplexer = new Mock<IConnectionMultiplexer>().Object;
        var connectCount = 0;
        var connector = new RedisConnector(() => Interlocked.Increment(ref connectCount) < 3
            ? throw new InvalidOperationException("Test")
            : Task.FromResult(multiplexer), mustStart: false) {
            ConnectRetryDelays = RetryDelaySeq.Fixed(0.01),
        };
        await Delay(0.1);
        connectCount.Should().Be(0);

        // act
        var results = await Task.WhenAll(connector.GetMultiplexer(), connector.GetMultiplexer())
            .WaitAsync(TimeSpan.FromSeconds(10));

        // assert
        results.Should().AllSatisfy(x => x.Should().BeSameAs(multiplexer));
        connectCount.Should().Be(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ComponentShouldRetryAfterFactoryError(bool isCancellation)
    {
        // arrange
        var multiplexer = new Mock<IConnectionMultiplexer>().Object;
        var connector = new RedisConnector(() => Task.FromResult(multiplexer));
        Exception error = isCancellation ? new OperationCanceledException() : new InvalidOperationException("Test");
        var callCount = 0;
        var component = new RedisComponent<string>(connector,
            _ => ++callCount == 1 ? throw error : "ok");

        // act + assert
        await Assert.ThrowsAnyAsync<Exception>(() => component.Get().AsTask());
        (await component.Get()).Should().Be("ok");
        (await component.Get()).Should().Be("ok");
        callCount.Should().Be(2);
    }

    [Fact(Skip = "This test must be executed manually w/ manual Redis start/stop")]
    public async Task WatchConnectionTest()
    {
        // arrange
        var hash = GetRedisDb().GetHash("watch-connection");

        // act + assert
        while (true) {
            try {
                await hash.Clear();
                for (var i = 0;; i++) {
                    var value = await hash.Increment("x");
                    WriteLine(value.ToString());
                    value.Should().Be(i + 1);
                    await Delay(1);
                }
            }
            catch (Exception e) {
                WriteLine($"Error: {e.GetType()}, {e.Message}");
            }
        }
    }
}
