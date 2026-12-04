using ActualLab.Collections.Internal;
using ActualLab.IO;
using ActualLab.Reflection;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
#if NET8_0_OR_GREATER
using Nerdbank.MessagePack;
using PolyType.ReflectionProvider;
#endif
using TextOrBytes = ActualLab.Serialization.TextOrBytes;

namespace ActualLab.Tests.Serialization;

public class SerializationTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void ExceptionInfoSerialization()
    {
        // act + assert: empty info
        var n = default(ExceptionInfo);
        n.ToException().Should().BeNull();
        n = new ExceptionInfo(null!);
        n = n.AssertPassesThroughAllSerializers(Out);
        n.ToException().Should().BeNull();

        // arrange
        var e = new InvalidOperationException("Fail!");
        var p = e.ToExceptionInfo();

        // act
        p = p.AssertPassesThroughAllSerializers(Out);
        var e1 = p.ToException();

        // assert
        e1.Should().BeOfType<InvalidOperationException>();
        e1!.Message.Should().Be(e.Message);
    }

    [Fact]
    public void TypeDecoratingSerializerTest()
    {
        // arrange
        var serializer = TypeDecoratingTextSerializer.Default;

        var value = new Tuple<DateTime>(DateTime.Now);

        // act
        var json = serializer.Write<object>(value);
        WriteLine(json);

        var deserialized = (Tuple<DateTime>)serializer.Read<object>(json);

        // assert
        deserialized.Item1.Should().Be(value.Item1);
    }

    [Fact]
    public void UnitSerialization()
    {
        default(Unit).AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void MomentSerialization()
    {
        default(Moment).AssertPassesThroughAllSerializers(Out);
        Moment.EpochStart.AssertPassesThroughAllSerializers(Out);
        Moment.Now.AssertPassesThroughAllSerializers(Out);
        new Moment(DateTime.MinValue.ToUniversalTime()).AssertPassesThroughAllSerializers(Out);
        new Moment(DateTime.MaxValue.ToUniversalTime()).AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void TypeRefSerialization()
    {
        default(TypeRef).AssertPassesThroughAllSerializers(Out);
        new TypeRef(typeof(bool)).AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void ResultSerialization()
    {
        default(Result<int>).AssertPassesThroughAllSerializers(Out);
        Result.New(1).AssertPassesThroughAllSerializers(Out);
        var r = Result.NewError<int>(new InvalidOperationException()).PassThroughAllSerializers();
        r.Error.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public void SymbolSerialization()
    {
        default(Symbol).AssertPassesThroughAllSerializers(Out);
        Symbol.Empty.AssertPassesThroughAllSerializers(Out);
        new Symbol(null!).AssertPassesThroughAllSerializers(Out);
        new Symbol("").AssertPassesThroughAllSerializers(Out);
        new Symbol("1234").AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void VersionSetSerialization()
    {
        Test(null);
        Test(new VersionSet());
        Test(new VersionSet(("", new Version())));
        Test(new VersionSet(("X", "1.0"), ("Y", "1.1.1")));

        Assert.Throws<ArgumentException>(() => new VersionSet(("X", "A")));
        Assert.Throws<ArgumentException>(() => new VersionSet(("X", "1"), ("X", "2")));

        void Test(VersionSet? s) {
            WriteLine(s?.ToString() ?? "null");
            var hs = s.PassThroughAllSerializers();
            hs.Should().Be(s);
        }
    }

    [Fact]
    public void RpcHeaderSerialization()
    {
        Test(default);
        Test(new RpcHeader("a"));
        Test(new RpcHeader("a", "b"));
        Test(new RpcHeader("", "b"));
        Test(new RpcHeader("xxx", "yyy"));

        void Test(RpcHeader h) {
            var hs = h.PassThroughAllSerializers();
            hs.Name.Should().Be(h.Name);
            hs.Value.Should().Be(h.Value);
        }
    }

    [Fact]
    public void RpcHandshakeSerialization()
    {
        Test(new RpcHandshake(default, null, default, 0, 0));
        Test(new RpcHandshake(default, null, default, 1, 1));

        var hs = new RpcHandshake(new Guid(), new VersionSet(("Test", "1.0")), new Guid(), 2, 2);
        Test(hs);
        Test(hs with { Secret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8" });

        // Old RpcHandshake -> new RpcHandshake test
        var ohs = new OldRpcHandshake(hs.RemotePeerId, hs.RemoteApiVersionSet, hs.RemoteHubId);
        ohs.AssertPassesThroughAllSerializers<OldRpcHandshake, RpcHandshake>(AssertEqual);

        // The Secret is append-only, so both directions must still work across the arity change
        var ohs5 = new OldRpcHandshake5(hs.RemotePeerId, hs.RemoteApiVersionSet, hs.RemoteHubId, 2, 2);
        ohs5.AssertPassesThroughAllSerializers<OldRpcHandshake5, RpcHandshake>((value, expected) => {
            AssertEqual5(value, expected);
            value.Secret.Should().BeNull();
        });
        (hs with { Secret = "ignored-by-an-old-reader" })
            .AssertPassesThroughAllSerializers<RpcHandshake, OldRpcHandshake5>(
                (value, expected) => AssertEqual5(expected, value));

        static void Test(RpcHandshake h) {
            var hs = h.PassThroughAllSerializers();
            hs.Should().Be(h);
        }

        static void AssertEqual(RpcHandshake value, OldRpcHandshake expected) {
            value.RemotePeerId.Should().Be(expected.RemotePeerId);
            value.RemoteHubId.Should().Be(expected.RemoteHubId);
            value.RemoteApiVersionSet!.Value.Should().Be(expected.RemoteApiVersionSet!.Value);
        }

        static void AssertEqual5(RpcHandshake value, OldRpcHandshake5 expected) {
            value.RemotePeerId.Should().Be(expected.RemotePeerId);
            value.RemoteHubId.Should().Be(expected.RemoteHubId);
            value.RemoteApiVersionSet!.Value.Should().Be(expected.RemoteApiVersionSet!.Value);
            value.ProtocolVersion.Should().Be(expected.ProtocolVersion);
            value.Index.Should().Be(expected.Index);
        }
    }

    [Fact]
    public void RpcNoWaitSerialization()
    {
        var x = default(RpcNoWait);
        var o = default(OldRpcNoWait);

        WriteLine("New:");
        x.PassThroughAllSerializers(Out);
        WriteLine("Old:");
        o.PassThroughAllSerializers(Out);

        WriteLine("Old to new:");
        o.AssertPassesThroughAllSerializers<OldRpcNoWait, RpcNoWait>((_, _) => {}, Out);
        WriteLine("New to old:");
        x.AssertPassesThroughAllSerializers<RpcNoWait, OldRpcNoWait>((_, _) => {}, Out);
    }

    [Fact]
    public void RpcObjectIdSerialization()
    {
        Test(default);
        Test(new RpcObjectId(new Guid(), 2));

        void Test(RpcObjectId o) {
            var os = o.PassThroughAllSerializers();
            os.HostId.Should().Be(o.HostId);
            os.LocalId.Should().Be(o.LocalId);
        }
    }

    [Fact]
    public void FilePathSerialization()
    {
        default(FilePath).AssertPassesThroughAllSerializers(Out);
        FilePath.Empty.AssertPassesThroughAllSerializers(Out);
        FilePath.New("C:\\").AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void JsonStringSerialization()
    {
        default(JsonString).AssertPassesThroughAllSerializers(Out);
        JsonString.Null.AssertPassesThroughAllSerializers(Out);
        JsonString.Empty.AssertPassesThroughAllSerializers(Out);
        new JsonString("1").AssertPassesThroughAllSerializers(Out);
        new JsonString("12").AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void ByteStringSerialization()
    {
        var e0 = Test(default);
        var e1 = Test(ByteString.Empty);
        var e2 = Test(new ByteString(null!));
        var e3 = Test(new ByteString([]));
        e3.Should().Be(e0).And.Be(e1).And.Be(e2);
        e3.GetHashCode().Should().Be(e0.GetHashCode()).And.Be(e1.GetHashCode()).And.Be(e2.GetHashCode());

        var s1 = Test(new ByteString([1]));
        s1.Should().NotBe(e0);
        s1.GetHashCode().Should().NotBe(e0.GetHashCode());

        var s2 = Test(new ByteString([1, 2]));
        s2.Should().NotBe(e0);
        s2.GetHashCode().Should().NotBe(e0.GetHashCode());

        var s3 = Test(new ByteString(Enumerable.Range(0, 500).Select(i => (byte)i).ToArray()));
        s3.Should().NotBe(e0);
        s3.GetHashCode().Should().NotBe(e0.GetHashCode());

        ByteString Test(ByteString src) {
            var dst = src.PassThroughAllSerializers(Out);
            src.GetHashCode().Equals(dst.GetHashCode()).Should().BeTrue();
            src.Equals(dst).Should().BeTrue();
            src.Span.SequenceEqual(dst.Span).Should().BeTrue();
            return src;
        }
    }

    [Fact]
    public void TextOrBytesSerialization()
    {
        Test(default);

        Test(TextOrBytes.EmptyText);
        Test(new TextOrBytes(""));
        Test(new TextOrBytes("1"));
        Test(new TextOrBytes("2"));

        Test(TextOrBytes.EmptyBytes);
        Test(new TextOrBytes(ByteString.EmptyBytes));
        Test(new TextOrBytes([1]));
        Test(new TextOrBytes([1, 2]));

        void Test(TextOrBytes src) {
            var dst = src.PassThroughAllSerializers(Out);
            dst.Format.Should().Be(src.Format);
            dst.Bytes.SequenceEqual(src.Bytes).Should().BeTrue();
        }
    }

    [Fact]
    public void OptionSerialization()
    {
        default(Option<int>).AssertPassesThroughAllSerializers(Out);
        Option.None<int>().AssertPassesThroughAllSerializers(Out);
        Option.Some(0).AssertPassesThroughAllSerializers(Out);
        Option.Some(1).AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void ImmutableBimapSerialization()
    {
        default(ImmutableBimap<string, string>).AssertPassesThroughAllSerializers(Out);
        var m = new ImmutableBimap<string, int>().PassThroughAllSerializers();
        m.Forward.Count.Should().Be(0);
        m.Backward.Count.Should().Be(0);

        m = new ImmutableBimap<string, int>() {
            Forward = new Dictionary<string, int>() {{ "A", 1 }}
        };
        m.Backward.Count.Should().Be(1);
        m.Backward[1].Should().Be("A");

        var m1 = m.PassThroughAllSerializers(Out);
        m1.Forward.Should().BeEquivalentTo(m.Forward);
        m1.Backward.Should().BeEquivalentTo(m.Backward);
    }

#pragma warning disable CS0618 // OptionSet / ImmutableOptionSet are obsolete, but still serializable

    [Fact]
    public void OptionSetSerialization()
    {
        // act + assert: default
        default(OptionSet).AssertPassesThroughAllSerializers(Out);

        // arrange
        var s = new OptionSet();
        s.Set(3);
        s.Set("X");
        s.Set((1, "X"));

        // act
        var s1 = s.PassThroughAllSerializers(Out);

        // assert
        s1.Items.Should().BeEquivalentTo(s.Items);
    }

    [Fact]
    public void ImmutableOptionSetSerialization()
    {
        // act + assert: default
        default(ImmutableOptionSet).AssertPassesThroughAllSerializers(
            x => x.Items.IsEmpty.Should().BeTrue(),
            Out);

        // arrange
        var s = new ImmutableOptionSet();
        s = s.Set(3);
        s = s.Set("X");
        s = s.Set((1, "X"));

        // act
        var s1 = s.PassThroughAllSerializers(Out);

        // assert
        s1.Items.Should().BeEquivalentTo(s.Items);
    }

#pragma warning restore CS0618

    [Fact]
    public void UniSerializedSerialization()
    {
        UniSerialized.New(default(Unit)).AssertPassesThroughAllSerializers(Out);
        UniSerialized.New(1).AssertPassesThroughAllSerializers(Out);
        UniSerialized.New((int?)null).AssertPassesThroughAllSerializers(Out);
        UniSerialized.New((int?)1).AssertPassesThroughAllSerializers(Out);
        UniSerialized.New((string?)null).AssertPassesThroughAllSerializers(Out);
        UniSerialized.New("").AssertPassesThroughAllSerializers(Out);
        UniSerialized.New("A").AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void TypeDecoratingUniSerializedSerialization()
    {
        TypeDecoratingUniSerialized.New<TypeSchema.Any, Unit>(default(Unit)).AssertPassesThroughAllSerializers(Out);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, int>(1).AssertPassesThroughAllSerializers(Out);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, int?>((int?)null).AssertPassesThroughAllSerializers(Out);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, int?>((int?)1).AssertPassesThroughAllSerializers(Out);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, string?>((string?)null).AssertPassesThroughAllSerializers(Out);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, string>("").AssertPassesThroughAllSerializers(Out);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, string>("A").AssertPassesThroughAllSerializers(Out);
    }

    [Fact]
    public void PropertyBagItemSerialization()
    {
        PropertyBagItem.New("X", default(Unit)).AssertPassesThroughAllSerializers(Out);
        var a = PropertyBagItem.New("X", 3).AssertPassesThroughAllSerializers(Out);
        a.Value.Should().Be(3);
        var b = PropertyBagItem.New("X", (int?)3).AssertPassesThroughAllSerializers(Out);
        b.Value.Should().Be(3);
    }

    [Fact]
    public void PropertyBagSerialization()
    {
        // act + assert: default
        default(PropertyBag).AssertPassesThroughAllSerializers();

        // arrange
        var s = new PropertyBag();
        s.KeylessSet(default(Unit));
        s.KeylessSet(3);
        s.KeylessSet((int?)4);
        s.KeylessSet("X");
        WriteLine(s.ToString());

        // act
        var s1 = s.PassThroughSystemJsonSerializer(Out);
        WriteLine(s1.ToString());

        // assert
        s1.Items.Should().BeEquivalentTo(s.Items, o => o.ComparingRecordsByMembers());
    }

    [Fact]
    public void MutablePropertyBagSerialization()
    {
        // act + assert: default
        default(MutablePropertyBag).AssertPassesThroughAllSerializers();

        // arrange
        var s = new MutablePropertyBag();
        s.KeylessSet(default(Unit));
        s.KeylessSet(3);
        s.KeylessSet((int?)4);
        s.KeylessSet("X");
        WriteLine(s.ToString());

        // act
        var s1 = s.PassThroughAllSerializers(Out);
        WriteLine(s.ToString());

        // assert
        s1.Items.Should().BeEquivalentTo(s.Items, o => o.ComparingRecordsByMembers());
    }

    [Fact]
    public void ValueTupleSerialization()
    {
        // System.Text.Json fails to serialize ValueTuple fields, see:
        // - https://stackoverflow.com/questions/70436689/net-jsonserializer-does-not-serialize-tuples-values

        // arrange
        var s = (1, "X");
        WriteLine(s.ToString());

        // act
        var s1 = s.PassThroughSystemJsonSerializer(Out);
        WriteLine(s1.ToString());

        // assert
        s1.Should().NotBe(s);
    }

    [Fact]
    public void BoxSerialization()
    {
        Test(0);
        Test(1);
        Test((string?)null);
        Test("");
        Test("s");
        return;

        void Test<T>(T value) {
            var box = Box.New(value);
            var serializedBox = box.PassThroughAllSerializers();
            serializedBox.Should().Be(box);
            serializedBox.Value.Should().Be(value);
        }
    }

    [Fact]
    public void MutableBoxSerialization()
    {
        Test(0);
        Test(1);
        Test((string?)null);
        Test("");
        Test("s");
        return;

        void Test<T>(T value) {
            var box = MutableBox.New(value);
            var serializedBox = box.PassThroughAllSerializers();
            serializedBox.Value.Should().Be(value);
        }
    }

    [Fact]
    public void ApiMapNerdbankConverterEdgeCases()
    {
        // Empty
        var empty = new ActualLab.Api.ApiMap<string, string>();
        var s0 = empty.PassThroughAllSerializers(Out);
        s0.Should().BeEmpty();

        // Populated
        var populated = new ActualLab.Api.ApiMap<string, int> {
            ["alpha"] = 1,
            ["beta"] = 2,
            ["gamma"] = 3,
        };
        var s1 = populated.PassThroughAllSerializers(Out);
        s1.Should().BeEquivalentTo(populated);

        // Nerdbank-only check — verify the closed generic converter is picked up even when
        // the dictionary value type itself needs a registered converter (Moment here).
        var withValueConverter = new ActualLab.Api.ApiMap<string, Moment> {
            ["t0"] = new Moment(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)),
            ["t1"] = new Moment(new DateTime(2024, 6, 7, 8, 9, 10, DateTimeKind.Utc)),
        };
        var s2 = withValueConverter.PassThroughAllSerializers(Out);
        s2.Should().BeEquivalentTo(withValueConverter);
    }

#pragma warning disable CS0618 // ImmutableOptionSet is obsolete, but its converter is still tested

    [Fact]
    public void ImmutableOptionSetNerdbankConverterEdgeCases()
    {
        // Nil / empty
        default(ImmutableOptionSet).PassThroughAllSerializers(Out)
            .Items.IsEmpty.Should().BeTrue();

        // Values of different kinds (primitives, strings, value-tuple). Symbol is intentionally
        // omitted — the underlying transcoding layer (NewtonsoftJsonSerialized<object>) normalises
        // Symbol to string, so the round-trip isn't reference-identical for that specific type.
        var s = new ImmutableOptionSet()
            .Set(42)
            .Set("hello")
            .Set((1, "X"));
        var roundTripped = s.PassThroughAllSerializers(Out);
        roundTripped.Items.Should().BeEquivalentTo(s.Items);
    }

#pragma warning restore CS0618

    [Fact]
    public void TypeDecoratingUniSerializedNerdbankConverterEdgeCases()
    {
        TypeDecoratingUniSerialized.New<TypeSchema.Any, object>("hello").PassThroughAllSerializers(Out)
            .Value.Should().Be("hello");
        TypeDecoratingUniSerialized.New<TypeSchema.Any, object>(42).PassThroughAllSerializers(Out)
            .Value.Should().Be(42);
        TypeDecoratingUniSerialized.New<TypeSchema.Any, object>(new Moment(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)))
            .PassThroughAllSerializers(Out)
            .Value.Should().BeOfType<Moment>();
    }

#if NET8_0_OR_GREATER

    [Fact]
    public void TypeDecoratingUniSerializedShouldUseOwningNerdbankSerializer()
    {
        // arrange
        var converter = new TrackingIntConverter();
        var defaultSerializer = NerdbankMessagePackByteSerializer.DefaultSerializer;
        var serializer = defaultSerializer with {
            Converters = [converter, .. defaultSerializer.Converters],
        };
        var byteSerializer = new NerdbankMessagePackByteSerializer(
            serializer,
            ReflectionTypeShapeProvider.Default);
        var typedSerializer = byteSerializer.ToTyped<TypeDecoratingUniSerialized<TypeSchema.Any, int>>();
        var value = TypeDecoratingUniSerialized.New<TypeSchema.Any, int>(42);

        // act
        using var data = typedSerializer.Write(value);
        var result = typedSerializer.Read(data.WrittenMemory, out _);

        // assert
        result.Value.Should().Be(42);
        converter.WriteCount.Should().Be(1);
        converter.ReadCount.Should().Be(1);
    }

    private sealed class TrackingIntConverter : MessagePackConverter<int>
    {
        public int ReadCount { get; private set; }
        public int WriteCount { get; private set; }

        public override int Read(ref MessagePackReader reader, SerializationContext context)
        {
            ReadCount++;
            return reader.ReadInt32() - 1000;
        }

        public override void Write(ref MessagePackWriter writer, in int value, SerializationContext context)
        {
            WriteCount++;
            writer.Write(value + 1000);
        }
    }

#endif
}
