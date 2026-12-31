using ActualLab.Net;
using ActualLab.Rpc;
using ActualLab.Testing.Collections;

namespace ActualLab.Tests.Net;

[Collection(nameof(TimeSensitiveTests)), Trait("Category", nameof(TimeSensitiveTests))]
public class ConnectorTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public static async Task BasicTest()
    {
        // arrange
        var clock = CpuClock.Instance;
        var connectionDelay = TimeSpan.FromSeconds(0.25);
        var disconnectedUntil = default(Moment);

        var c = new Connector<Connection>(async ct => {
            // ReSharper disable once AccessToModifiedClosure
            if (clock.Now <= disconnectedUntil)
                throw RpcReconnectFailedException.ReconnectFailed();
            await Task.Delay(connectionDelay, ct).ConfigureAwait(false);
            return new Connection();
        }) {
            ReconnectDelayer = new RetryDelayer() { Delays = RetryDelaySeq.Exp(0.25, 2, 0, 2) }
        };

        // act + assert: the first connection attempt is cancelled
        var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => c.GetConnection(cts.Token));
        c.IsConnected.Value.Value.Should().BeFalse();

        // act + assert: connect
        var c1 = await c.GetConnection(CancellationToken.None);
        c1.Should().NotBeNull();
        await c.IsConnected
            .When(x => x.ValueOrDefault, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(0.2), CancellationToken.None);

        // act + assert: drop and reconnect
        c.DropConnection(c1, new RpcReconnectFailedException());
        await c.IsConnected
            .When(x => x.Error is RpcReconnectFailedException, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(0.1), CancellationToken.None);
        await c.IsConnected
            .When(x => x.ValueOrDefault, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(0.7), CancellationToken.None);
        var c2 = await c.GetConnection(CancellationToken.None);
        c2.Should().NotBeSameAs(c1);

        // act + assert: drop and reconnect after 2 failed retries
        disconnectedUntil = clock.Now + TimeSpan.FromSeconds(0.4); // 2 retry delays
        c.DropConnection(c2, new RpcReconnectFailedException());
        await c.IsConnected
            .When(x => x.Error is RpcReconnectFailedException, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(0.1), CancellationToken.None);
        await c.IsConnected
            .When(x => x.ValueOrDefault, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(1) + connectionDelay, CancellationToken.None);
        var c3 = await c.GetConnection(CancellationToken.None);
        c3.Should().NotBeSameAs(c2);

        // act + assert: drop and reconnect once more
        c.DropConnection(c3, new RpcReconnectFailedException());
        await c.IsConnected
            .When(x => x.Error is RpcReconnectFailedException, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(0.1), CancellationToken.None);
        await c.IsConnected
            .When(x => x.ValueOrDefault, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(0.7), CancellationToken.None);
        var c4 = await c.GetConnection(CancellationToken.None);
        c4.Should().NotBeSameAs(c3);
    }

    [Fact]
    public async Task DropConnectionShouldWorkRightAfterConnect()
    {
        // arrange
        await using var c = new Connector<Connection>(static _ => Task.FromResult(new Connection()));

        for (var i = 0; i < 2000; i++) {
            // act
            var connection = await c.GetConnection(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            c.DropConnection(connection, null);
            var newConnection = await c.GetConnection(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

            // assert
            newConnection.Should().NotBeSameAs(connection, $"it was dropped (iteration #{i})");
        }
    }

    [Fact]
    public async Task DisposeShouldPublishDisconnectedState()
    {
        // arrange
        var c = new Connector<Connection>(static _ => Task.FromResult(new Connection()));
        var connection = await c.GetConnection(CancellationToken.None);
        var connectedState = await c.IsConnected
            .When(x => x.ValueOrDefault, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        // act
        await c.DisposeAsync();

        // assert
        var nextState = await connectedState.WhenNext().WaitAsync(TimeSpan.FromSeconds(10));
        nextState!.Value.Should().Be(new Result<bool>(false));
        c.DropConnection(connection, null); // Shouldn't throw
    }

    // Nested types

    public class Connection
    {
        private static int _lastId;

        public int Id { get; }

        public Connection()
            => Id = Interlocked.Increment(ref _lastId);
    }
}
