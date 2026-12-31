using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Caching;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Rpc.Serialization;

namespace ActualLab.Tests.Rpc;

public class RpcMessageSerializerV7Test(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly byte[] Hash = Enumerable.Range(100, 9).Select(x => (byte)x).ToArray();

    [Theory]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    [InlineData("json7")]
    [InlineData("json7np")]
    public void HeadersShouldRoundTrip(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);
        RpcHeader[] headers = [
            new(WellKnownRpcHeaders.Hash, "text hash"),
            new(WellKnownRpcHeaders.W3CTraceParent, new byte[RpcActivityInjector.BinaryTraceParentSize]),
            new(WellKnownRpcHeaders.W3CTraceParent, new byte[3]),
            new(WellKnownRpcHeaders.W3CTraceParent, "00-text"),
            new(WellKnownRpcHeaders.W3CTraceState, "a=b"),
            new(new RpcHeaderKey(new string('#', 1)), new byte[] { 1 }), // Not resolved to the well-known key
            new("custom", ""),
            new("заголовок", "значение"),
            new("custom", new byte[63]),
            new("custom", new byte[64]),
            new("custom", new byte[RpcByteMessageSerializer.MaxHeaderSize]),
            new("custom", new string('a', RpcByteMessageSerializer.MaxHeaderSize)),
            new(new string('n', byte.MaxValue), "value"),
            new RpcHeader("slice", new byte[] { 1, 2, 3, 4 }).Slice(1, 2),
            new RpcHeader("slice", "text").Slice(1, 2),
        ];

        // act
        var message = host.ReadFrame(host.WriteFrame(host.NewMessage(5, headers, [1, 2, 3]))).Single();

        // assert
        message.Headers!.Select(Describe).Should().Equal(headers.Select(Describe));
        message.Headers![5].Key.Name.Should().BeSameAs(WellKnownRpcHeaders.Hash.Name);
    }

    [Theory]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    [InlineData("json7")]
    public void HashesOfAnySizeShouldRoundTrip(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);
        var hashes = Enumerable.Range(0, 65)
            .Select(n => Enumerable.Range(1, n).Select(x => (byte)x).ToArray())
            .ToArray();
        var messages = hashes
            .Select((hash, i) => host.NewMessage(i, [WellKnownRpcHeaders.Hash.With(hash)], [1]))
            .ToArray();

        // act
        var headers = host.ReadFrame(host.WriteFrame(messages)).Select(m => m.Headers!.Single()).ToArray();

        // assert
        headers.Select(Describe).Should()
            .Equal(hashes.Select(hash => Describe(WellKnownRpcHeaders.Hash.With(hash))));
    }

    [Theory]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    [InlineData("msgpack6c")]
    [InlineData("json7")]
    public void RelatedIdsShouldRoundTrip(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);
        var ids = new long[] { 1_000_000, 1_000_001, 5, 5, 0, -7, long.MaxValue, long.MinValue, 1 };
        var messages = ids.Select(id => host.NewMessage(id, null, [1])).ToArray();

        // act: the second frame must not depend on the first one
        var frame1 = host.WriteFrame(messages);
        var frame2 = host.WriteFrame(messages);

        // assert
        frame2.Should().Equal(frame1);
        host.ReadFrame(frame1).Select(m => m.RelatedId).Should().Equal(ids);
        host.ReadFrame(frame2).Select(m => m.RelatedId).Should().Equal(ids);
    }

    [Theory]
    [InlineData("msgpack7", true)]
    [InlineData("msgpack7c", true)]
    [InlineData("msgpack6c", false)]
    [InlineData("json7", false)]
    public void RepeatedMethodShouldBeSentOnce(string formatKey, bool isOmitted)
    {
        // arrange
        using var host = new Host(formatKey);
        var (ok, error) = (host.OkMethodDef, host.ErrorMethodDef);
        var methods = new[] { ok, ok, error, error, ok };
        var tooLargeHeader = new RpcHeader("h", new byte[RpcByteMessageSerializer.MaxHeaderSize + 1]);

        // act
        var frame = host.WriteFrame(methods.Select(m => host.NewMessage(1, null, [1], m)).ToArray());
        var frameWithFailure = host.WriteFrame(
            host.NewMessage(1, null, [1], ok),
            host.NewMessage(1, [tooLargeHeader], [1], error),
            host.NewMessage(1, null, [1], ok));
        var sizeOf1 = host.WriteFrame(host.NewMessage(1, null, [1], ok)).Length;
        var sizeOf2 = host.WriteFrame(host.NewMessage(1, null, [1], ok), host.NewMessage(1, null, [1], ok)).Length;

        // assert
        host.ReadFrame(frame).Select(m => m.MethodRef.HashCode).Should().Equal(methods.Select(m => m.Ref.HashCode));
        host.ReadFrame(frameWithFailure).Select(m => m.MethodRef.HashCode)
            .Should().Equal(ok.Ref.HashCode, ok.Ref.HashCode);
        if (isOmitted)
            sizeOf2.Should().Be(sizeOf1 + 4);
        else
            sizeOf2.Should().BeGreaterThan(sizeOf1 * 2 - 1);
    }

    [Theory]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public void FirstMessageWithoutMethodShouldBeRejected(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);
        var message = host.NewMessage(1, null, [1]);
        var frame = host.WriteFrame(message, message);
        var secondMessage = frame[^4..];

        // act + assert
        host.ReadFrame(frame).Should().HaveCount(2); // Its method must not be available in the next frame
        host.ReadFrame(secondMessage).Should().BeEmpty();
    }

    [Theory]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public void FailedMessageShouldNotAffectRelatedIds(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);
        var tooLargeHeader = new RpcHeader("h", new byte[RpcByteMessageSerializer.MaxHeaderSize + 1]);

        // act
        var frame = host.WriteFrame(
            host.NewMessage(100, null, [1]),
            host.NewMessage(200, [tooLargeHeader], [1]),
            host.NewMessage(101, null, [1]));

        // assert
        host.ReadFrame(frame).Select(m => m.RelatedId).Should().Equal(100, 101);
    }

    [Theory]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public void MalformedFrameShouldNotAffectNextOne(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);
        var frame = host.WriteFrame(host.NewMessage(100, null, [1]), host.NewMessage(101, null, [1]));

        // act
        var malformedFrameMessages = host.ReadFrame(frame[..^1]);
        var messages = host.ReadFrame(frame);

        // assert
        malformedFrameMessages.Select(m => m.RelatedId).Should().Equal(100);
        messages.Select(m => m.RelatedId).Should().Equal(100, 101);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(20_000)]
    [InlineData(3_000_000)]
    public void ArgumentsSerializedInPlaceShouldRoundTrip(int length)
    {
        // arrange
        using var host = new Host("msgpack7c");
        var text = new string('x', length);
        var arguments = ArgumentList.New(text);
        using var expected = new ArrayPoolBuffer<byte>(256, mustClear: false);
        host.Peer.ArgumentListSerializer.Serialize(arguments, false, expected);
        RpcHeader[] headers = [new(WellKnownRpcHeaders.Hash, Hash)];

        // act
        var message = host.ReadFrame(host.WriteFrame(host.NewMessage(1, headers, arguments))).Single();

        // assert
        message.ArgumentData.Span.SequenceEqual(expected.WrittenSpan).Should().BeTrue();
        message.Headers!.Single().Bytes.ToArray().Should().Equal(Hash);
    }

    [Fact]
    public void WireSizeShouldBeSmall()
    {
        // arrange
        using var v7 = new Host("msgpack7c");
        using var v6 = new Host("msgpack6c");
        var emptyHash = WellKnownRpcHeaders.Hash.With([]);
        var traceParent = WellKnownRpcHeaders.W3CTraceParent.With(new byte[RpcActivityInjector.BinaryTraceParentSize]);

        // act + assert: type and header count, ID, size, data (the method is the same)
        GetSize(v7).Should().Be(1 + 1 + 1 + 1);
        GetSize(v7, [.. Enumerable.Repeat(emptyHash, 6)]).Should().Be(4 + 6);
        GetSize(v7, [.. Enumerable.Repeat(emptyHash, 7)]).Should().Be(4 + 1 + 7);
        GetSize(v7, emptyHash).Should().Be(4 + 1);
        GetSize(v7, WellKnownRpcHeaders.Hash.With(Hash)).Should().Be(4 + 10);
        GetSize(v7, WellKnownRpcHeaders.Hash.With(new byte[32])).Should().Be(4 + 33);
        GetSize(v7, WellKnownRpcHeaders.Hash.With(new byte[33])).Should().Be(4 + 35);
        GetSize(v7, traceParent).Should().Be(4 + 26);
        GetSize(v7, WellKnownRpcHeaders.Hash.With(new byte[2])).Should().Be(4 + 3);
        GetSize(v6, WellKnownRpcHeaders.Hash.With(Hash)).Should().Be(1 + 2 + 4 + 4 + 1 + 15);
        return;

        int GetSize(Host host, params RpcHeader[] headers) {
            var frame1 = host.WriteFrame(host.NewMessage(1000, null, [1]));
            var frame2 = host.WriteFrame(host.NewMessage(1000, null, [1]), host.NewMessage(1001, headers, [1]));
            return frame2.Length - frame1.Length;
        }
    }

    [Theory]
    [InlineData("msgpack7", 0)]
    [InlineData("msgpack7c", 0)]
    [InlineData("msgpack7c", 6)]
    [InlineData("msgpack7c", 7)]
    [InlineData("msgpack7c", 31)]
    public void MessageWithoutArgumentsShouldRoundTrip(string formatKey, int headerCount)
    {
        // arrange
        using var host = new Host(formatKey);
        var hash = WellKnownRpcHeaders.Hash.With(Hash);
        var headers = Enumerable.Repeat(hash, headerCount).ToArray();
        var message = host.NewMessage(5, headers, ArgumentList.Empty);

        // act
        var frame1 = host.WriteFrame(message);
        var frame2 = host.WriteFrame(message, message, host.NewMessage(6, headers, [1]), message);
        var messages = host.ReadFrame(frame2);

        // assert
        host.ReadFrame(frame1).Single().ArgumentData.Length.Should().Be(0);
        messages.Select(m => m.RelatedId).Should().Equal(5, 5, 6, 5);
        messages.Select(m => m.ArgumentData.Length).Should().Equal(0, 0, 1, 0);
        messages.Should().OnlyContain(m => m.Headers.OrEmpty().Length == headerCount);
        if (headerCount == 0) // The prefix and RelatedId
            host.WriteFrame(message, message).Length.Should().Be(frame1.Length + 2);
    }

    [Fact]
    public void TooManyHeadersShouldBeRejected()
    {
        // arrange
        using var host = new Host("msgpack7c");
        var headers = Enumerable.Repeat(WellKnownRpcHeaders.Hash.With([]), 32).ToArray();
        var frame = host.WriteFrame(host.NewMessage(1, headers[1..], [1]));
        frame.AsSpan(0, 2).ToArray().Should().Equal(0xE0, 31);

        // act
        frame[1] = 32;

        // assert
        host.WriteFrame(host.NewMessage(1, headers, [1])).Should().BeEmpty();
        host.ReadFrame([.. frame, frame[^1]]).Should().BeEmpty();
    }

    [Fact]
    public void SmallHeaderCountInExtraByteShouldBeSupported()
    {
        // arrange
        using var host = new Host("msgpack7c");
        var hash = WellKnownRpcHeaders.Hash.With(Hash);
        var message = host.NewMessage(1, [hash, hash], [1]);
        var frame = host.WriteFrame(message, message);
        frame[0].Should().Be(2 << 5);

        // act
        var messages = host.ReadFrame([7 << 5, 2, .. frame.AsSpan(1)]);

        // assert
        messages.Should().HaveCount(2);
        messages.Should().OnlyContain(m => m.Headers!.Length == 2 && m.ArgumentData.Length == 1);
        host.ReadFrame([7 << 5]).Should().BeEmpty();
    }

    [Fact]
    public void TooLargeCallTypeIdShouldBeRejected()
    {
        // arrange
        using var host = new Host("msgpack7c");
        var ok = host.NewMessage(1, null, [1]);
        RpcOutboundMessage NewMessage(byte callTypeId) {
            var context = new RpcOutboundContext(host.Peer) { CallTypeId = callTypeId };
            return new(context, host.OkMethodDef, 2, false, null, new byte[] { 1 });
        }

        // act
        var messages = host.ReadFrame(host.WriteFrame(ok, NewMessage(8), NewMessage(7), ok));

        // assert
        messages.Select(m => (m.CallTypeId, m.RelatedId)).Should()
            .Equal((ok.CallTypeId, 1), (7, 2), (ok.CallTypeId, 1));
    }

    [Fact]
    public void UnknownHeaderCodeShouldBeRejected()
    {
        // arrange
        using var host = new Host("msgpack7c");
        var frame = host.WriteFrame(host.NewMessage(1, [WellKnownRpcHeaders.Hash.With([])], [1]));
        frame[^1].Should().Be(1, "it's the code of an empty hash");
        frame[^1] = 0x7F;

        // act + assert
        host.ReadFrame(frame).Should().BeEmpty();
    }

    [Fact]
    public void TextFormatShouldBeReadable()
    {
        // arrange
        using var host = new Host("json7");
        RpcHeader[] headers = [new(WellKnownRpcHeaders.Hash, new byte[] { 251, 255, 254 }), new("h", "v")];

        // act
        var text = Encoding.UTF8.GetString(host.WriteFrame(host.NewMessage(7, headers, [(byte)'1'])));

        // assert
        Out.WriteLine(text);
        text.Should().Contain("""
            "Headers":["#","+//+","h",["v"]]
            """.Trim());
    }

    [Theory]
    [InlineData("""["#","+//+"]""", true)]
    [InlineData("""["#",["+//+"]]""", true)]
    [InlineData("""["#","not base64"]""", false)]
    [InlineData("""["#",[]]""", false)]
    [InlineData("""["#",["a","b"]]""", false)]
    [InlineData("""["#",{"base64":"+//+"}]""", false)]
    [InlineData("""["#"]""", false)]
    public void MalformedJsonHeadersShouldBeRejected(string headersJson, bool isValid)
    {
        // arrange
        using var host = new Host("json7");
        var frame = Encoding.UTF8.GetString(host.WriteFrame(host.NewMessage(7, [new("h", "v")], [(byte)'1'])));
        var newFrame = frame.Replace("""["h",["v"]]""", headersJson);
        newFrame.Should().NotBe(frame);

        // act
        var messages = host.ReadFrame(Encoding.UTF8.GetBytes(newFrame));

        // assert
        messages.Count.Should().Be(isValid ? 1 : 0);
    }

    [Fact]
    public void LargestJsonTextHeadersShouldFitEnvelopeLimit()
    {
        // arrange
        using var host = new Host("json7");
        var value = new string('\u0001', RpcTextMessageSerializerV3.MaxHeaderValueSize);
        var headers = Enumerable.Range(0, RpcTextMessageSerializerV3.MaxHeaderCount)
            .Select(i => new RpcHeader(
                new string('\u0001', RpcTextMessageSerializerV3.MaxHeaderKeySize - 2) + i.ToString("00"), value))
            .ToArray();

        // act
        var frame = host.WriteFrame(host.NewMessage(long.MinValue, headers, [(byte)'1']));
        var message = host.ReadFrame(frame).Single();

        // assert
        frame.Length.Should().BeLessThanOrEqualTo(RpcTextMessageSerializerV7.GetMaxMessageSize(1));
        message.Headers!.Select(Describe).Should().Equal(headers.Select(Describe));
    }

    [Theory]
    [InlineData("msgpack6c")]
    [InlineData("json5")]
    public void OldFormatsShouldSendBytesAsBase64(string formatKey)
    {
        // arrange
        using var host = new Host(formatKey);

        // act
        var frame = host.WriteFrame(host.NewMessage(1, [WellKnownRpcHeaders.Hash.With(Hash)], [1]));
        var header = host.ReadFrame(frame).Single().Headers!.Single();

        // assert
        header.Format.Should().Be(DataFormat.Text);
        header.AsText().Should().Be(Convert.ToBase64String(Hash));
        header.AsBytes().Should().Equal(Hash);
    }

    [Theory]
    [InlineData(ActivityTraceFlags.None, null)]
    [InlineData(ActivityTraceFlags.Recorded, "a=b")]
    public void BinaryTraceParentShouldRoundTrip(ActivityTraceFlags flags, string? traceState)
    {
        // arrange
        using var host = new Host("msgpack7c");
        var context = new ActivityContext(
            ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), flags, traceState);

        // act
        var headers = RpcActivityInjector.Inject(null, context, DataFormat.Bytes);
        var message = host.ReadFrame(host.WriteFrame(host.NewMessage(1, headers, [1]))).Single();
        var isExtracted = RpcActivityInjector.TryExtract(message.Headers, out var extracted);

        // assert
        isExtracted.Should().BeTrue();
        extracted.TraceId.Should().Be(context.TraceId);
        extracted.SpanId.Should().Be(context.SpanId);
        extracted.TraceFlags.Should().Be(flags);
        extracted.TraceState.Should().Be(traceState);
        extracted.IsRemote.Should().BeTrue();
    }

    // Private methods

    private static string Describe(RpcHeader header)
        => $"{header.Name}|{header.Format}|{header.AsText()}";

    // Nested types

    private sealed class Host : IDisposable
    {
        private const int FrameHeaderSize = sizeof(int);

        private readonly ServiceProvider _services;
        private readonly RpcFrameCodec _codec;

        public RpcClientPeer Peer { get; }
        public RpcMethodDef OkMethodDef => _services.GetRequiredService<RpcSystemCallSender>().OkMethodDef;
        public RpcMethodDef ErrorMethodDef => _services.GetRequiredService<RpcSystemCallSender>().ErrorMethodDef;

        public Host(string formatKey)
        {
            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
            services.AddRpc();
            _services = services.BuildServiceProvider();
            Peer = new RpcClientPeer(_services.RpcHub(), RpcRef.NewClient("v7-test", formatKey).Route);
            Peer.MessageSerializer.Should().NotBeNull();
            var meter = new Meter($"v7-test-{Guid.NewGuid():N}");
            _codec = new RpcFrameCodec(
                Peer.MessageSerializer, meter.CreateCounter<long>("in"), meter.CreateCounter<long>("out"),
                errorLog: null, FrameHeaderSize);
        }

        public void Dispose()
            => _services.Dispose();

        public RpcOutboundMessage NewMessage(
            long relatedId, RpcHeader[]? headers, byte[] argumentData, RpcMethodDef? methodDef = null)
            => new(new RpcOutboundContext(Peer), methodDef ?? OkMethodDef, relatedId, false, headers, argumentData);

        public RpcOutboundMessage NewMessage(long relatedId, RpcHeader[]? headers, ArgumentList arguments)
        {
            var context = new RpcOutboundContext(Peer) { Arguments = arguments, MethodDef = OkMethodDef };
            return new(context, OkMethodDef, relatedId, false, headers);
        }

        public byte[] WriteFrame(params RpcOutboundMessage[] messages)
        {
            using var buffer = new ArrayPoolBuffer<byte>(64, mustClear: false);
            buffer.Advance(FrameHeaderSize);
            foreach (var message in messages) {
                try {
                    _codec.Serialize(message, buffer);
                }
                catch (Exception e) {
                    e.Message.Should().MatchRegex("Header|limit|CallTypeId");
                }
            }
            return buffer.WrittenSpan[FrameHeaderSize..].ToArray();
        }

        public List<RpcInboundMessage> ReadFrame(byte[] frame)
        {
            var messages = new List<RpcInboundMessage>();
            var offset = 0;
            while (offset < frame.Length) {
                if (_codec.TryDeserialize(frame, ref offset, frame.Length) is { } message)
                    messages.Add(message);
            }
            return messages;
        }
    }
}
