using ActualLab.Rpc;
using ActualLab.Rpc.Compression;
using ActualLab.Compression;

namespace ActualLab.Tests.Rpc;

public class RpcWireFormatConfigurationTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void AddCompressedVariantsTest()
    {
        // arrange
        var f = new RpcWireFormatConfiguration();

        // act + assert: all formats
        f.AddCompressedVariants("lz4", LZ4ByteCodec.Default);
        f.ContainsKey("msgpack6c-lz4").Should().BeTrue();
        f.ContainsKey("msgpack6c-lz4f").Should().BeFalse();
        f.ContainsKey("json5-lz4").Should().BeFalse();
        f.ContainsKey("msgpack6c-lz4-lz4").Should().BeFalse();

        // act + assert: filtered formats
        f.AddCompressedVariants(
            "lz4f", LZ4ByteCodec.Default, RpcCompressionMode.Full, filter: x => x.Key == "msgpack6");
        f.ContainsKey("msgpack6-lz4f").Should().BeTrue();
        f.ContainsKey("msgpack6c-lz4f").Should().BeFalse();
    }

    [Fact]
    public void CompressedVariantsShouldInheritBackendOnlyRestriction()
    {
        // arrange
        var f = new RpcWireFormatConfiguration {
            BackendOnlyFormatKeys = ImmutableHashSet.Create("msgpack6"),
        };

        // act
        f.AddCompressedVariants("lz4", LZ4ByteCodec.Default);

        // assert
        f.BackendOnlyFormatKeys.Should().BeEquivalentTo("msgpack6", "msgpack6-lz4");
    }

    [Fact]
    public void RepeatedAddCompressedVariantsShouldFailTest()
    {
        // arrange
        var f = new RpcWireFormatConfiguration();
        f.AddCompressedVariants("lz4", LZ4ByteCodec.Default);
        f.AddCompressedVariants("lz4f", LZ4ByteCodec.Default, RpcCompressionMode.Full);
        f.DefaultFormat = f["msgpack6c-lz4f"];
        var formats = f.ToDictionary(x => x.Key, x => x.Value);

        // act + assert
        Assert.Throws<InvalidOperationException>(
            () => f.AddCompressedVariants("lz4f", LZ4ByteCodec.Default, RpcCompressionMode.Full));
        Assert.Throws<InvalidOperationException>(
            () => f.AddCompressedVariants("lz4f", LZ4ByteCodec.Default, RpcCompressionMode.Full,
                filter: x => x.Key.StartsWith("msgpack6c", StringComparison.Ordinal)));
        f.Should().BeEquivalentTo(formats, "a failed call must add nothing");
        f.DefaultFormat.Should().BeSameAs(f["msgpack6c-lz4f"]);

        // act + assert: the resolver
        var resolver = new RpcWireFormatResolver(f);
        resolver.DefaultFormat.Should().BeSameAs(f["msgpack6c-lz4f"]);
        resolver.Get("").Should().BeSameAs(resolver.DefaultFormat);
    }

    [Fact]
    public void AddCompressedVariantsShouldNotReplaceExistingFormatsTest()
    {
        // arrange
        var f = new RpcWireFormatConfiguration();
        var custom = RpcDefaultWireFormats.MessagePackV6C.WithCompression("lz4", LZ4ByteCodec.Default);
        f.Add(custom);

        // act + assert
        Assert.Throws<InvalidOperationException>(() => f.AddCompressedVariants("lz4", LZ4ByteCodec.Default));
        f["msgpack6c-lz4"].Should().BeSameAs(custom);
        f.ContainsKey("msgpack6-lz4").Should().BeFalse();
    }

    [Fact]
    public void AddCompressedVariantsShouldUseLiteralSuffixTest()
    {
        // arrange
        var f = new RpcWireFormatConfiguration();

        // act
        f.AddCompressedVariants("lz4f", LZ4ByteCodec.Default, RpcCompressionMode.Full);
        f.AddCompressedVariants("x", LZ4ByteCodec.Default, filter: x => x.Key == "msgpack6");

        // assert
        f["msgpack6c-lz4f"].CompressionMode.Should().Be(RpcCompressionMode.Full);
        f["msgpack6c-lz4f"].CompressionFormat.Should().BeSameAs(RpcCompressionFormat.LZ4);
        f["msgpack6-x"].CompressionMode.Should().Be(RpcCompressionMode.ServerToClient);
        f.ContainsKey("msgpack6c-lz4").Should().BeFalse();
        f.ContainsKey("msgpack6c-x").Should().BeFalse();
    }

    [Fact]
    public void DefaultFormatShouldBeMessagePackV7Test()
    {
        // act
        var resolver = new RpcWireFormatResolver(new RpcWireFormatConfiguration());

        // assert
        resolver.DefaultFormat.Should().BeSameAs(RpcDefaultWireFormats.MessagePackV7);
        resolver.Get("").Should().BeSameAs(RpcDefaultWireFormats.MessagePackV7);
    }

    [Fact]
    public void ReplacingDefaultFormatRebindsItTest()
    {
        // arrange
        var f = new RpcWireFormatConfiguration();
        var source = f.DefaultFormat;
        var replacement = new RpcWireFormat(source.Key,
            () => source.ArgumentListSerializer,
            source.MessageSerializerFactory,
            DataFormat.Bytes);

        // act
        f.Add(replacement);

        // assert
        f.DefaultFormat.Should().BeSameAs(replacement);
        new RpcWireFormatResolver(f).DefaultFormat.Should().BeSameAs(replacement);
    }

    [Fact]
    public void ResolverRejectsUnregisteredDefaultFormatTest()
    {
        // act + assert: an unregistered format
        var f = new RpcWireFormatConfiguration();
        f.DefaultFormat = RpcDefaultWireFormats.MessagePackV6.WithCompression("lz4", LZ4ByteCodec.Default);
        Assert.Throws<ArgumentException>(() => new RpcWireFormatResolver(f));

        // act + assert: another instance with the same key
        f = new RpcWireFormatConfiguration();
        f.AddCompressedVariants("lz4", LZ4ByteCodec.Default);
        // Same key, other instance
        f.DefaultFormat = RpcDefaultWireFormats.MessagePackV6C.WithCompression("lz4", LZ4ByteCodec.Default);
        Assert.Throws<ArgumentException>(() => new RpcWireFormatResolver(f));
    }

    [Fact]
    public void ConfigureWireFormatsTest()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddRpc().ConfigureWireFormats(f => {
            f.Remove("msgpack5", "msgpack5c");
            f.AddCompressedVariants("lz4", LZ4ByteCodec.Default);
            f.DefaultFormat = f["msgpack6c-lz4"];
            f.BackendOnlyFormatKeys = f.BackendOnlyFormatKeys.Add("json5np");
        });

        // act
        var c = services.BuildServiceProvider();

        // assert
        var resolver = c.GetRequiredService<RpcWireFormatResolver>();
        resolver.DefaultFormat.Key.Should().Be("msgpack6c-lz4");
        resolver.TryGet("msgpack5", out _).Should().BeFalse();
        GetRejectionReason(resolver, "msgpack5").Should().NotBeNull();
        GetRejectionReason(resolver, "json5np").Should().NotBeNull();
        GetRejectionReason(resolver, "msgpack6c-lz4").Should().BeNull();
        GetRejectionReason(resolver, "").Should().BeNull();

        var configuration = c.GetRequiredService<RpcConfiguration>().WireFormats;
        configuration.IsFrozen.Should().BeTrue();
        Assert.ThrowsAny<Exception>(() => configuration.Remove("json5"));
    }

    [Fact]
    public void OnlyBackendShouldGetBackendOnlyDefaultFormat()
    {
        // arrange
        var formats = new RpcWireFormatConfiguration();
        formats.BackendOnlyFormatKeys = formats.BackendOnlyFormatKeys.Add(formats.DefaultFormat.Key);

        // act
        var resolver = new RpcWireFormatResolver(formats);

        // assert
        var defaultKey = resolver.DefaultFormat.Key;
        GetRejectionReason(resolver, "").Should().Contain($"'{defaultKey}'");
        GetRejectionReason(resolver, "", isBackend: true).Should().BeNull();
        GetRejectionReason(resolver, defaultKey).Should().NotBeNull();
        GetRejectionReason(resolver, defaultKey, isBackend: true).Should().NotBeNull();
    }

    // Private methods

    private static string? GetRejectionReason(RpcWireFormatResolver resolver, string key, bool isBackend = false)
        => resolver.GetClientRejectionReason(RpcRef.NewServer("client", key, isBackend));
}
