using ActualLab.Rpc;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Testing;
using ActualLab.Testing;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// Checks how the sender splits stream items into messages;
/// rpc-stream-sender-batching.test.ts does the same for the TypeScript one.
/// </summary>
public class RpcStreamSenderBatchingTest(ITestOutputHelper @out) : RpcLocalTestBase(@out)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly Channel<object?> _source = Channel.CreateUnbounded<object?>();
    private readonly MessageRecorder _recorder = new();

    protected override void ConfigureServices(ServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddSingleton<StreamFactory>();
        services.AddSingleton(_ => new RpcDiagnosticsOptions {
            CallLoggerFactory = (peer, log, _) => new RpcCallLogger(peer, log, LogLevel.Debug) {
                Filter = (_, call) => {
                    _recorder.Record(call);
                    return false;
                },
            },
        });
        services.AddRpc().AddServerAndClient<IStreamSenderBatchingTestService, StreamSenderBatchingTestService>();
    }

    [Theory]
    [MemberData(nameof(RpcTestFormats.Conformance), MemberType = typeof(RpcTestFormats))]
    public async Task ReadyItemsShouldBeSentAsOneBatch(string wireFormat)
    {
        // arrange
        WireFormat = wireFormat;
        await using var services = CreateServices();
        WriteRange(0, 5);
        _source.Writer.Complete();

        // act
        var items = await Consume(services, new RpcStream<int>(ReadSource()));

        // assert
        items.Should().Equal(0, 1, 2, 3, 4);
        AssertSent("0: [0 1 2 3 4]", "5: end");
    }

    [Theory]
    [InlineData(1, "0: 0", "1: 1", "2: 2", "3: 3", "4: 4", "5: end")]
    [InlineData(2, "0: [0 1]", "2: [2 3]", "4: 4", "5: end")]
    [InlineData(5, "0: [0 1 2 3 4]", "5: end")]
    public async Task BatchShouldBeLimitedToBatchSize(int batchSize, params string[] expected)
    {
        // arrange
        await using var services = CreateServices();
        WriteRange(0, 5);
        _source.Writer.Complete();

        // act
        var items = await Consume(services, new RpcStream<int>(ReadSource()) { BatchSize = batchSize });

        // assert
        items.Should().Equal(0, 1, 2, 3, 4);
        AssertSent(expected);
    }

    [Fact]
    public async Task SlowSourceItemsShouldBeSentWithoutDelay()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var stream = await GetStream(services, new RpcStream<int>(ReadSource()));
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);

        // act & assert
        for (var i = 0; i < 3; i++) {
            WriteRange(i, 1);
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            enumerator.Current.Should().Be(i);
        }
        AssertSent("0: 0", "1: 1", "2: 2");
    }

    [Fact]
    public async Task BatchShouldNotExceedAckWindow()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        WriteRange(0, 7);
        _source.Writer.Complete();
        var stream = await GetStream(services, new RpcStream<int>(ReadSource()) { AckPeriod = 4, AckAdvance = 4 });
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);

        // act & assert
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        await Task.Delay(100); // Nothing else may be sent until the next ack
        AssertSent("0: [0 1 2 3]");

        var items = new List<int> { enumerator.Current };
        while (await enumerator.MoveNextAsync())
            items.Add(enumerator.Current);
        items.Should().Equal(0, 1, 2, 3, 4, 5, 6);
        var sent = _recorder.GetMessages();
        sent.Length.Should().BeGreaterThan(2);
        sent.SelectMany(x => x.Items).Should().Equal("0", "1", "2", "3", "4", "5", "6", "end");
        sent.Should().OnlyContain(x => x.Items.Length <= 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchShouldPrecedeSourceError(bool isRealTime)
    {
        // arrange
        await using var services = CreateServices();
        WriteRange(0, 3);
        _source.Writer.Complete(new InvalidOperationException("The source failed."));

        // act
        var consume = () => Consume(services, new RpcStream<int>(ReadSource()) { IsRealTime = isRealTime });

        // assert
        await consume.Should().ThrowAsync<InvalidOperationException>().WithMessage("The source failed.");
        AssertSent("0: [0 1 2]", "3: The source failed.");
    }

    [Fact]
    public async Task LostItemsShouldBeResentAsOneBatch()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var connection = services.GetRequiredService<RpcTestClient>().GetConnection(x => !x.IsBackend);
        WriteRange(0, 1);
        var stream = await GetStream(services, new RpcStream<int>(ReadSource()));
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();

        // act
        await connection.Disconnect();
        for (var i = 1; i <= 3; i++) {
            // These items are sent one by one, and all of them are lost
            WriteRange(i, 1);
            var lastMessage = $"{i}: {i}";
            await TestExt.When(() => _recorder.GetMessages()[^1].ToString().Should().Be(lastMessage), Timeout);
        }
        _recorder.Clear();
        await connection.Connect();

        // assert
        for (var i = 1; i <= 3; i++) {
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            enumerator.Current.Should().Be(i);
        }
        AssertSent("1: [1 2 3]");
    }

    [Fact]
    public async Task ReplayMayStartInTheMiddleOfBatch()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        WriteRange(0, 5);
        var stream = await GetStream(services, new RpcStream<int>(ReadSource()));
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        AssertSent("0: [0 1 2 3 4]");

        // act
        var peer = stream.Peer!;
        peer.Hub.InternalServices.SystemCallSender.Ack(peer, stream.Id.LocalId, 2, stream.Id.HostId);

        // assert
        await TestExt.When(() => AssertSent("0: [0 1 2 3 4]", "2: [2 3 4]"), Timeout);
        WriteRange(5, 1);
        for (var i = 1; i <= 5; i++) {
            (await enumerator.MoveNextAsync()).Should().BeTrue();
            enumerator.Current.Should().Be(i);
        }
    }

    [Fact]
    public async Task RealTimeStreamShouldBatchOnlyItemsLeftAfterCompaction()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        WriteRange(10, 4);
        var stream = await GetStream(services, new RpcStream<int>(ReadSource()) {
            IsRealTime = true,
            AckPeriod = 4,
            AckAdvance = 4,
            CanSkipTo = x => x % 10 == 0,
        });
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        WriteRange(18, 5); // The window is full, so these items wait for the next ack

        // act
        var items = new List<int> { enumerator.Current };
        while (items[^1] != 22 && await enumerator.MoveNextAsync())
            items.Add(enumerator.Current);

        // assert
        items.Should().Equal(10, 11, 12, 13, 20, 21, 22);
        AssertSent("0: [10 11 12 13]", "4: [20 21 22]");
    }

    [Fact]
    public async Task PolymorphicStreamShouldBatchItemsOfSameReferenceType()
    {
        // arrange
        await using var services = CreateServices();
        foreach (var item in new object?[] { 1, 2, "a", "b", null, Tuple.Create(3), Tuple.Create(4) })
            _source.Writer.TryWrite(item);
        _source.Writer.Complete();
        services.GetRequiredService<StreamFactory>().NewObjectStream = () => new RpcStream<object?>(ReadSource<object?>());
        using var cts = new CancellationTokenSource(Timeout);
        var stream = await services.RpcHub().GetClient<IStreamSenderBatchingTestService>().GetObjectStream(cts.Token);

        // act
        var items = await stream.ToListAsync(cts.Token);

        // assert
        items.Should().Equal(1, 2, "a", "b", null, Tuple.Create(3), Tuple.Create(4));
        AssertSent("0: 1", "1: 2", "2: [a b null]", "5: [(3) (4)]", "7: end");
    }

    // Batch helpers

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryBatchOfBatchHelpersShouldBeSentInOneMessage(bool useBatchAndFlatten)
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        var options = new BatchOptions(3, TimeSpan.FromHours(1));
        var source = useBatchAndFlatten
            ? ReadSource().BatchAndFlatten(options)
            : ReadSource().Batch(options).Flatten();
        var stream = await GetStream(services, new RpcStream<int>(source));
        var readTask = stream.ToListAsync(cts.Token);

        // act
        for (var i = 0; i < 5; i++) {
            WriteRange(i, 1);
            await TestExt.When(() => _source.Reader.Count.Should().Be(0), Timeout);
            await Task.Delay(20); // Without batching, the item would be sent now
            _recorder.GetMessages().Length.Should().BeLessThanOrEqualTo(i < 2 ? 0 : 1);
        }
        _source.Writer.Complete();

        // assert
        (await readTask).Should().Equal(0, 1, 2, 3, 4);
        AssertSent("0: [0 1 2]", "3: [3 4]", "5: end");
    }

    [Fact]
    public async Task BatchOfBatchHelpersShouldBeSplitByAckWindow()
    {
        // arrange
        await using var services = CreateServices();
        using var cts = new CancellationTokenSource(Timeout);
        WriteRange(0, 6);
        _source.Writer.Complete();
        var source = ReadSource().BatchAndFlatten(new(3, TimeSpan.FromHours(1)));
        var stream = await GetStream(services, new RpcStream<int>(source) { AckPeriod = 4, AckAdvance = 4 });
        await using var enumerator = stream.GetAsyncEnumerator(cts.Token);

        // act
        (await enumerator.MoveNextAsync()).Should().BeTrue();
        await TestExt.When(() => _recorder.GetMessages().Sum(x => x.Items.Length).Should().Be(4), Timeout);
        await Task.Delay(100); // Nothing else may be sent until the next ack

        // assert
        _recorder.GetMessages().Sum(x => x.Items.Length).Should().Be(4);
        var items = new List<int> { enumerator.Current };
        while (await enumerator.MoveNextAsync())
            items.Add(enumerator.Current);
        items.Should().Equal(0, 1, 2, 3, 4, 5);
        _recorder.GetMessages().SelectMany(x => x.Items).Should().Equal("0", "1", "2", "3", "4", "5", "end");
    }

    // Private methods

    private static Task<RpcStream<int>> GetStream(IServiceProvider services, RpcStream<int> stream)
    {
        services.GetRequiredService<StreamFactory>().NewStream = () => stream;
        return services.RpcHub().GetClient<IStreamSenderBatchingTestService>().GetStream();
    }

    private static async Task<List<int>> Consume(IServiceProvider services, RpcStream<int> stream)
    {
        using var cts = new CancellationTokenSource(Timeout);
        return await (await GetStream(services, stream)).ToListAsync(cts.Token);
    }

    private void WriteRange(int start, int count)
    {
        for (var i = 0; i < count; i++)
            _source.Writer.TryWrite(start + i);
    }

    private IAsyncEnumerable<int> ReadSource()
        => ReadSource<int>();

    private async IAsyncEnumerable<T> ReadSource<T>([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (await _source.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            while (_source.Reader.TryRead(out var item))
                yield return (T)item!;
    }

    private void AssertSent(params string[] expected)
        => _recorder.GetMessages().Select(x => x.ToString()).Should().Equal(expected);

    // Nested types

    private sealed record SentMessage(long Index, string[] Items, bool IsBatch)
    {
        public override string ToString()
        {
            var items = Items.ToDelimitedString(" ");
            return IsBatch ? $"{Index}: [{items}]" : $"{Index}: {items}";
        }
    }

    private sealed class MessageRecorder
    {
        private readonly ConcurrentQueue<SentMessage> _messages = new();

        public SentMessage[] GetMessages()
            => _messages.ToArray();

        public void Clear()
        {
            while (_messages.TryDequeue(out _)) { }
        }

        public void Record(RpcCall call)
        {
            if (call is not RpcOutboundCall outboundCall)
                return;

            var sender = call.MethodDef.Hub.InternalServices.SystemCallSender;
            var arguments = outboundCall.Context.Arguments!;
            string[] items;
            if (call.MethodDef == sender.ItemMethodDef)
                items = [Format(arguments.GetUntyped(1))];
            else if (call.MethodDef == sender.BatchMethodDef)
                items = ((IEnumerable)arguments.GetUntyped(1)!).Cast<object?>().Select(Format).ToArray();
            else if (call.MethodDef == sender.EndMethodDef) {
                var error = arguments.Get<ExceptionInfo>(1);
                items = [error.IsNone ? "end" : error.Message];
            }
            else
                return;

            _messages.Enqueue(new(arguments.Get<long>(0), items, call.MethodDef == sender.BatchMethodDef));
        }

        // Private methods

        private static string Format(object? item)
            => item?.ToString() ?? "null";
    }

    public sealed class StreamFactory
    {
        public Func<RpcStream<int>> NewStream { get; set; } = null!;
        public Func<RpcStream<object?>> NewObjectStream { get; set; } = null!;
    }
}

public interface IStreamSenderBatchingTestService : IRpcService
{
    Task<RpcStream<int>> GetStream(CancellationToken cancellationToken = default);
    Task<RpcStream<object?>> GetObjectStream(CancellationToken cancellationToken = default);
}

public class StreamSenderBatchingTestService(RpcStreamSenderBatchingTest.StreamFactory streamFactory)
    : IStreamSenderBatchingTestService
{
    public Task<RpcStream<int>> GetStream(CancellationToken cancellationToken = default)
        => Task.FromResult(streamFactory.NewStream.Invoke());

    public Task<RpcStream<object?>> GetObjectStream(CancellationToken cancellationToken = default)
        => Task.FromResult(streamFactory.NewObjectStream.Invoke());
}
