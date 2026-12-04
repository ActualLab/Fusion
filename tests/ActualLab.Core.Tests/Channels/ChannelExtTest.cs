using System.Text;
using ActualLab.Testing.Channels;
using ActualLab.Testing.Logging;

namespace ActualLab.Tests.Channels;

public class ChannelExtTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task WithTextSerializerShouldRoundTripItems()
    {
        // arrange
        var downstream = ChannelPair.CreateTwisted<string>(new UnboundedChannelOptions());
        var serializer = SystemJsonSerializer.Default.ToTyped<TestItem>();
        var channel = downstream.Channel1.WithTextSerializer(serializer);

        // act
        await channel.Writer.AssertWrite(new TestItem(1, "a"), Timeout);
        var json = await downstream.Channel2.Reader.AssertRead(Timeout);
        await downstream.Channel2.Writer.AssertWrite(serializer.Write(new TestItem(2, "b")), Timeout);
        var item = await channel.Reader.AssertRead(Timeout);

        // assert
        serializer.Read(json).Should().Be(new TestItem(1, "a"));
        item.Should().Be(new TestItem(2, "b"));
    }

    [Fact]
    public async Task WithByteSerializerShouldRoundTripItems()
    {
        // arrange
        var downstream = ChannelPair.CreateTwisted<ReadOnlyMemory<byte>>(new UnboundedChannelOptions());
        var serializer = SystemJsonSerializer.Default.ToTyped<TestItem>();
        var channel = downstream.Channel1.WithByteSerializer(serializer);

        // act
        await channel.Writer.AssertWrite(new TestItem(1, "a"), Timeout);
        var data = await downstream.Channel2.Reader.AssertRead(Timeout);
        var input = Encoding.UTF8.GetBytes(serializer.Write(new TestItem(2, "b")));
        await downstream.Channel2.Writer.AssertWrite(input, Timeout);
        var item = await channel.Reader.AssertRead(Timeout);

        // assert
        serializer.Read(Encoding.UTF8.GetString(data.ToArray())).Should().Be(new TestItem(1, "a"));
        item.Should().Be(new TestItem(2, "b"));
    }

    [Fact]
    public async Task WithLoggerShouldLogBothDirections()
    {
        // arrange
        var loggerProvider = new CapturingLoggerProvider();
        var logger = loggerProvider.CreateLogger("Test");
        var downstream = ChannelPair.CreateTwisted<string>(new UnboundedChannelOptions());
        var channel = downstream.Channel1.WithLogger("Ch", logger, LogLevel.Information, maxLength: 3);

        // act
        await channel.Writer.AssertWrite("abcdef", Timeout);
        var sent = await downstream.Channel2.Reader.AssertRead(Timeout);
        await downstream.Channel2.Writer.AssertWrite("xyz", Timeout);
        var received = await channel.Reader.AssertRead(Timeout);

        // assert
        sent.Should().Be("abcdef");
        received.Should().Be("xyz");
        loggerProvider.Content.Should().Contain("Ch -> abc...").And.Contain("Ch <- xyz");
    }

    [Fact]
    public void WithLoggerShouldReturnSameChannelWhenLevelIsDisabled()
    {
        // arrange
        var channel = Channel.CreateUnbounded<string>();

        // act
        var result = channel.WithLogger("Ch", NullLogger.Instance, LogLevel.Information);

        // assert
        result.Should().BeSameAs(channel);
    }

    [Fact]
    public async Task ConsumeShouldDrainReaderAndRethrowItsError()
    {
        // arrange
        var channel1 = Channel.CreateUnbounded<int>();
        var channel2 = Channel.CreateUnbounded<int>();
        channel1.Writer.TryWrite(1);
        channel1.Writer.TryComplete();
        channel2.Writer.TryWrite(1);
        channel2.Writer.TryComplete(new InvalidOperationException());

        // act
        await channel1.Reader.Consume().WaitAsync(Timeout);
        var consume2 = () => channel2.Reader.Consume().WaitAsync(Timeout);

        // assert
        channel1.Reader.Completion.IsCompletedSuccessfully.Should().BeTrue();
        await Assert.ThrowsAsync<InvalidOperationException>(consume2);
    }

    [Fact]
    public async Task ConsumeSilentlyShouldSwallowReaderError()
    {
        // arrange
        var channel = Channel.CreateUnbounded<int>();
        channel.Writer.TryWrite(1);
        channel.Writer.TryComplete(new InvalidOperationException());

        // act
        await channel.Reader.ConsumeSilently().WaitAsync(Timeout);

        // assert
        channel.Reader.TryRead(out _).Should().BeFalse();
        channel.Reader.Completion.IsFaulted.Should().BeTrue();
    }

    // Nested types

    public sealed record TestItem(int Id, string Name);
}
