using ActualLab.IO;

namespace ActualLab.Tests.IO;

public class FilePathExtTest
{
    [Fact]
    public void EnumerateShouldListFilesAndDirectories()
    {
        // arrange
        var root = CreateTempDirectory();
        try {
            File.WriteAllText(root & "a.txt", "a");
            File.WriteAllText(root & "b.log", "b");
            Directory.CreateDirectory(root & "sub");
            File.WriteAllText(root & "sub" & "c.txt", "c");

            // act
            var files = root.EnumerateFiles()
                .Select(x => x.FileName.Value)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            var txtFiles = root.EnumerateFiles("*.txt").Select(x => x.FileName.Value).ToArray();
            var allTxtFiles = root.EnumerateFiles("*.txt", SearchOption.AllDirectories)
                .Select(x => x.FileName.Value).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var directories = root.EnumerateDirectories().Select(x => x.FileName.Value).ToArray();
            var subDirectories = root.EnumerateDirectories("s*").ToArray();
            var noDirectories = root.EnumerateDirectories("x*", SearchOption.AllDirectories).ToArray();
            var entries = root.EnumerateFileSystemEntries()
                .Select(x => x.FileName.Value)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            var logEntries = root.EnumerateFileSystemEntries("*.log").ToArray();
            var allEntries = root.EnumerateFileSystemEntries("*", SearchOption.AllDirectories).ToArray();

            // assert
            files.Should().Equal("a.txt", "b.log");
            txtFiles.Should().Equal("a.txt");
            allTxtFiles.Should().Equal("a.txt", "c.txt");
            directories.Should().Equal("sub");
            subDirectories.Should().HaveCount(1);
            noDirectories.Should().BeEmpty();
            entries.Should().Equal("a.txt", "b.log", "sub");
            logEntries.Should().HaveCount(1);
            allEntries.Should().HaveCount(4);
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void GetInfoShouldDescribeExistingPaths()
    {
        // arrange
        var root = CreateTempDirectory();
        try {
            var filePath = root & "a.txt";
            File.WriteAllText(filePath, "abc");

            // act
            var fileInfo = filePath.GetFileInfo();
            var directoryInfo = root.GetDirectoryInfo();

            // assert
            fileInfo.Exists.Should().BeTrue();
            fileInfo.Length.Should().Be(3);
            directoryInfo.Exists.Should().BeTrue();
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task WriteTextAndReadTextShouldRoundTrip()
    {
        // arrange
        var root = CreateTempDirectory();
        try {
            var path = root & "a.txt";

            // act
            await path.WriteText("Hello");
            var text = await path.ReadText();

            // assert
            text.Should().Be("Hello");
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task WriteLinesAndReadLinesShouldRoundTrip()
    {
        // arrange
        var root = CreateTempDirectory();
        try {
            var path = root & "lines.txt";
            var lines = new[] { "one", "two", "three" };

            // act
            await path.WriteLines(lines.ToAsyncEnumerable());
            var readLines = await path.ReadLines().ToListAsync();

            // assert
            readLines.Should().Equal(lines);
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ReadLinesShouldStopOnCancellation()
    {
        // arrange
        var root = CreateTempDirectory();
        try {
            var path = root & "lines.txt";
            File.WriteAllText(path, "one\ntwo\n");

            // act
            var readTask = path.ReadLines(new CancellationToken(true)).ToListAsync().AsTask();

            // assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => readTask);
        }
        finally {
            Directory.Delete(root, true);
        }
    }

    private static FilePath CreateTempDirectory()
    {
        var path = FilePath.GetTempPath() & $"fusion-file-path-ext-{Guid.NewGuid():N}";
        Directory.CreateDirectory(path);
        return path;
    }
}
