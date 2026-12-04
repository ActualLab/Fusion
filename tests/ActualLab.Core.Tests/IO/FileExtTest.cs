using System.Text;
using ActualLab.IO;

namespace ActualLab.Tests.IO;

public class FileExtTest
{
    [Fact]
    public async Task WriteTextAndReadTextShouldRoundTrip()
    {
        // arrange
        var path = NewTempPath();
        try {
            // act
            await FileExt.WriteText(path, "Hello, Мир!");
            var text = await FileExt.ReadText(path);

            // assert
            text.Should().Be("Hello, Мир!");
            File.ReadAllBytes(path).Take(3).Should().NotEqual([0xEF, 0xBB, 0xBF], "the default encoding has no BOM");
        }
        finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WriteTextShouldUseGivenEncoding()
    {
        // arrange
        var path = NewTempPath();
        try {
            // act
            await FileExt.WriteText(path, "abc", Encoding.Unicode);
            var bytes = File.ReadAllBytes(path);

            // assert
            bytes.Should().Equal(0xFF, 0xFE, (byte)'a', 0, (byte)'b', 0, (byte)'c', 0);
        }
        finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ReadTextShouldUseGivenEncoding()
    {
        // arrange
        var path = NewTempPath();
        try {
            File.WriteAllBytes(path, Encoding.Unicode.GetBytes("abc")); // No BOM

            // act
            var unicodeText = await FileExt.ReadText(path, Encoding.Unicode);
            var defaultText = await FileExt.ReadText(path);

            // assert
            unicodeText.Should().Be("abc");
            defaultText.Should().Be("a\0b\0c\0", "the default read encoding is UTF-8");
        }
        finally {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task WriteTextShouldCreateEmptyFileForNullContents()
    {
        // arrange
        var path = NewTempPath();
        try {
            // act
            await FileExt.WriteText(path, null);

            // assert
            File.Exists(path).Should().BeTrue();
            (await FileExt.ReadText(path)).Should().BeEmpty();
        }
        finally {
            File.Delete(path);
        }
    }

    private static string NewTempPath()
        => Path.Combine(Path.GetTempPath(), $"fusion-file-ext-{Guid.NewGuid():N}.txt");
}
