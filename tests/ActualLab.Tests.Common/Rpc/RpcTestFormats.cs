using ActualLab.Rpc;
using ActualLab.Rpc.Compression;
using ActualLab.Compression;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// Wire format sources for RPC theories: <see cref="Conformance"/> runs every format on build agents
/// and in full runs (ActualLab_FullTestRun=1) and three core ones otherwise; <see cref="Extra"/> holds the rest.
/// </summary>
public static class RpcTestFormats
{
    private static readonly bool UseFullMatrix = TestRunnerInfo.IsFullRun() || TestRunnerInfo.IsBuildAgent();
    private static readonly string[] ConformanceKeys = ["msgpack6", "msgpack6c", "json5"];

    // Every format the tests use: the built-in ones, the format packages' ones, and the LZ4 variants
    // of the uncompressed v6 binary ones. Tests pass it to their resolvers explicitly.
    public static readonly ImmutableList<RpcWireFormat> Catalog = NewCatalog();

    // The format of every test that isn't about formats: msgpack6 (the library default),
    // or the ActualLab_Tests_RpcFormat value ("Run-Tests.cmd ... --test-rpc-format <key>")
    public static readonly string Default = GetDefault();

    // The formats of the RPC conformance suite: msgpack6 (the library default), msgpack6c (what release clients use)
    // and json5 (the text format), or every Catalog key on build agents and in full runs
    public static readonly TheoryData<string> Conformance = NewData(UseFullMatrix
        ? Catalog.Select(x => x.Key)
        : ConformanceKeys);
    // Every Catalog key that isn't a fast-mode Conformance key, in every mode: the in-memory smoke subset runs them
    public static readonly TheoryData<string> Extra = NewData(Catalog.Select(x => x.Key).Except(ConformanceKeys));

    // Lets a container built outside RpcTestBase serve every format of the Catalog
    public static RpcBuilder AddTestFormats(this RpcBuilder rpc)
    {
        rpc.ConfigureWireFormats(f => f.Add([.. Catalog]));
        return rpc;
    }

    // Private methods

    private static string GetDefault()
    {
        var format = Environment.GetEnvironmentVariable("ActualLab_Tests_RpcFormat");
        if (format.IsNullOrEmpty())
            return "msgpack6";

        if (!NewCatalog().Any(x => string.Equals(x.Key, format, StringComparison.Ordinal)))
            throw new InvalidOperationException($"ActualLab_Tests_RpcFormat: unknown RPC wire format '{format}'.");

        return format;
    }

    private static ImmutableList<RpcWireFormat> NewCatalog()
    {
        var formats = RpcDefaultWireFormats.All.ToList();
        formats.AddRange([RpcDefaultWireFormats.MessagePackV6K, RpcDefaultWireFormats.MessagePackV6CK]);
#if !NETFRAMEWORK
        formats.AddRange(RpcMemoryPackWireFormats.All);
#endif
        formats.AddRange(RpcNewtonsoftJsonWireFormats.All);
#if NET8_0_OR_GREATER
        formats.AddRange(RpcNerdbankWireFormats.All);
#endif
        var lz4Sources = formats
            .Where(x => x.DataFormat == DataFormat.Bytes && x.Key.Contains("6"))
            .ToList();
        foreach (var format in lz4Sources)
            formats.AddRange([
                format.WithCompression("lz4", LZ4ByteCodec.Default),
                format.WithCompression("lz4f", LZ4ByteCodec.Default, RpcCompressionMode.Full),
            ]);
        return formats.ToImmutableList();
    }

    private static TheoryData<string> NewData(IEnumerable<string> formats)
    {
        var data = new TheoryData<string>();
        foreach (var format in formats)
            data.Add(format);
        return data;
    }
}
