using System.IO.Compression;
using System.Runtime.InteropServices;
using Errors = ActualLab.Internal.Errors;

namespace ActualLab.Compression;

/// <summary>
/// The <see cref="ByteCodec"/> of <see cref="DeflateByteEncoder"/> and <see cref="DeflateByteDecoder"/>,
/// backed by .NET's <see cref="DeflateStream"/>. It works everywhere, WASM included, except .NET Framework,
/// where <see cref="DeflateStream"/> can't be flushed. It doesn't support dictionaries.
/// </summary>
public sealed record DeflateByteCodec : ByteCodec
{
    private const string StrictValidationSwitchName = "System.IO.Compression.UseStrictValidation";

    // Strict validation makes DeflateStream reject any data without the final block, i.e. every frame
    public static bool IsSupported
        => !RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal)
            && !(AppContext.TryGetSwitch(StrictValidationSwitchName, out var isStrict) && isStrict);

    public static DeflateByteCodec Default { get; } = new();

    // It's local to the encoder: a decoder reads the output of any level
    public CompressionLevel Level { get; init; } = CompressionLevel.Fastest;

    public override string? DefaultName => HasDictionary ? null : "d";

    public override string ToString()
        => $"Deflate({Level})";

    public override ByteEncoder NewEncoder()
        => new DeflateByteEncoder(this);

    public override ByteDecoder NewDecoder()
        => new DeflateByteDecoder(this);

    // Internal methods

    internal void Validate()
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException(
                $"Deflate codec doesn't support .NET Framework and the '{StrictValidationSwitchName}' switch.");
        if (HasDictionary)
            throw Errors.NotSupported("Deflate codec doesn't support dictionaries.");
    }
}
