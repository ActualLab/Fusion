using ActualLab.IO;

namespace ActualLab.Tests.IO;

public class FilePathTest
{
    [Fact]
    public void FilePathsShouldSortOrdinally()
    {
        // arrange
        FilePath[] paths = ["b", "a/c", "B", "a"];

        // act
        var sorted = paths.OrderBy(x => x).Select(x => x.Value).ToArray();

        // assert
        sorted.Should().Equal("B", "a", "a/c", "b");
    }

    [Fact]
    public void GetApplicationCacheDirectoryShouldCreateStablePerAppDirectory()
    {
        // arrange
        var appId = $"fusion-file-path-test-{Guid.NewGuid():N}";
        var otherAppId = $"{appId}-other";

        // act
        var path = FilePath.GetApplicationCacheDirectory(appId);
        var samePath = FilePath.GetApplicationCacheDirectory(appId);
        var otherPath = FilePath.GetApplicationCacheDirectory(otherAppId);
        try {
            // assert
            Directory.Exists(path).Should().BeTrue();
            samePath.Should().Be(path);
            otherPath.Should().NotBe(path);
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!root.IsNullOrEmpty())
                path.Value.Should().StartWith((new FilePath(root) & "ActualLab").Value);
        }
        finally {
            Directory.Delete(path);
            Directory.Delete(otherPath);
        }
    }

    [Fact]
    public void IsWritableByOtherUsersShouldReflectGroupAndOtherWriteBits()
    {
        // arrange
        var path = FilePath.GetTempPath() & $"fusion-file-path-test-{Guid.NewGuid():N}";
        Directory.CreateDirectory(path);
        try {
#if NET7_0_OR_GREATER
            if (!OperatingSystem.IsWindows()) {
                var ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                File.SetUnixFileMode(path, ownerOnly);

                // act
                var isOwnerOnlyWritable = FilePath.IsWritableByOtherUsers(path);
                File.SetUnixFileMode(path, ownerOnly | UnixFileMode.OtherWrite);
                var isOtherWritable = FilePath.IsWritableByOtherUsers(path);
                var isMissingWritable = FilePath.IsWritableByOtherUsers(path & "missing");

                // assert
                isOwnerOnlyWritable.Should().BeFalse();
                isOtherWritable.Should().BeTrue();
                isMissingWritable.Should().BeFalse();
                return;
            }
#endif
            // act
            var isWritable = FilePath.IsWritableByOtherUsers(path);

            // assert
            isWritable.Should().BeFalse("permission bits are unknown here, and unknown is reported as false");
        }
        finally {
            Directory.Delete(path);
        }
    }
}
