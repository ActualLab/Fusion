using ActualLab.IO;
using ActualLab.Plugins;
using ActualLab.Plugins.Caching;
using ActualLab.Plugins.Internal;
using ActualLab.Plugins.Metadata;

namespace ActualLab.Tests.Plugins;

public class PluginTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public async Task GetPluginsShouldReturnNothingWhenThereAreNoPlugins()
    {
        // arrange
        await using var host = NewHost(typeof(TestPlugin));

        // act + assert
        host.GetPlugins<ITestPlugin>().Should().ContainSingle();
        host.GetPlugins<IUnusedPlugin>().Should().BeEmpty();
    }

    [Fact]
    public async Task DisposeShouldIgnorePluginsWithFailedConstructor()
    {
        // arrange
        var host = NewHost(typeof(TestPlugin), typeof(FailingPlugin));
        var plugin = host.GetPlugins<TestPlugin>().Single();
        Assert.ThrowsAny<Exception>(() => host.GetPlugins<FailingPlugin>().ToList());

        // act
        await host.DisposeAsync();

        // assert
        plugin.IsDisposed.Should().BeTrue();
    }

    [Fact]
    public async Task DisposeShouldWaitForRunningPluginConstructor()
    {
        // arrange
        var host = NewHost(typeof(GatedPlugin));
        var handle = host.GetRequiredService<IPluginInstanceHandle<GatedPlugin>>();
        var pluginTask = Task.Run(() => handle.Instance);
        await GatedPlugin.WhenStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // act
        var whenDisposing = TaskCompletionSourceExt.New<Unit>();
        var disposeTask = Task.Run(() => {
            whenDisposing.TrySetResult(default);
            handle.Dispose();
        });
        await whenDisposing.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Delay(0.1);
        disposeTask.IsCompleted.Should().BeFalse("the constructor is still running");
        GatedPlugin.WhenAllowed.Set();
        var plugin = await pluginTask.WaitAsync(TimeSpan.FromSeconds(10));
        await disposeTask.WaitAsync(TimeSpan.FromSeconds(10));

        // assert
        plugin.IsDisposed.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DependenciesShouldIncludePluginsOfReferencedAssemblies(bool resolveIndirectDependencies)
    {
        // act
        var plugins = new PluginSetInfo(
            [typeof(TestPlugin), typeof(FileSystemPluginFinder)],
            new PluginInfoProvider(),
            resolveIndirectDependencies);

        // assert
        plugins.InfoByType[typeof(TestPlugin)].AllDependencies.Should().Contain(typeof(FileSystemPluginFinder));
        plugins.InfoByType[typeof(FileSystemPluginFinder)].AllDependencies.Should().BeEmpty();
        plugins.TypesByBaseTypeOrderedByDependency[typeof(object)]
            .Should().Equal(typeof(FileSystemPluginFinder), typeof(TestPlugin));
    }

    [Fact]
    public async Task FinderShouldSkipNativeAssemblies()
    {
        // arrange
        var dir = NewTempDirectory();
        try {
            File.WriteAllText(dir & "native.dll", "Not a .NET assembly");
            var finder = new TestPluginFinder(new() { PluginDir = dir, UseCache = false });

            // act
            await finder.Run();

            // assert
            finder.FoundPlugins!.InfoByType.Should().BeEmpty();
        }
        finally {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FinderShouldMatchExclusionsWithFileNames()
    {
        // arrange
        var dir = NewTempDirectory();
        try {
            var pluginDir = dir & "Microsoft.Plugins";
            Directory.CreateDirectory(pluginDir);
            string[] fileNames = [
                "System.dll", "System.Text.Json.dll", "mscorlib.dll", "netstandard.dll", "Microsoft.X.dll",
                "MyApp.dll", "MyApp.System.Core.dll", "SystemX.dll",
            ];
            foreach (var fileName in fileNames)
                File.WriteAllText(pluginDir & fileName, "");
            var finder = new TestPluginFinder(new() { PluginDir = pluginDir, UseCache = false });

            // act
            var assemblyNames = finder.GetAssemblyNames();

            // assert
            assemblyNames.Should().BeEquivalentTo("MyApp.dll", "MyApp.System.Core.dll", "SystemX.dll");
        }
        finally {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FinderOptionsShouldNotResolveCacheDir()
    {
        // act
        var options = new FileSystemPluginFinder.Options();

        // assert
        options.CacheDir.IsEmpty.Should().BeTrue();
        Path.IsPathRooted(options.PluginDir).Should().BeTrue();
        new TestPluginFinder(options).ResolveCacheDir().Should().Be(FilePath.GetApplicationCacheDirectory());
        new TestPluginFinder(options with { CacheDir = "x" }).ResolveCacheDir().Should().Be(new FilePath("x"));
    }

    [Theory]
    [InlineData("{\"a\":")]
    [InlineData("[1]")]
    public async Task CacheShouldRecoverFromCorruptedFile(string content)
    {
        // arrange
        var dir = NewTempDirectory();
        try {
            var cache = new FileSystemCache<string, string>(dir, ".json", _ => "cache");
            File.WriteAllText(dir & "cache.json", content);

            // act + assert
            (await cache.TryGet("a")).HasValue.Should().BeFalse();
            await cache.Set("a", "b");
            (await cache.TryGet("a")).Should().Be(Option.Some("b"));
        }
        finally {
            Directory.Delete(dir, true);
        }
    }

    // Private methods

    private static IPluginHost NewHost(params Type[] pluginTypes)
        => new PluginHostBuilder()
            .UsePlugins(false, pluginTypes)
            .Build();

    private static FilePath NewTempDirectory()
    {
        var path = new FilePath(Path.GetTempPath()) & $"ActualLab-PluginTest-{Guid.NewGuid():N}";
        Directory.CreateDirectory(path);
        return path;
    }

    // Nested types

    public interface ITestPlugin;
    public interface IUnusedPlugin;

    public sealed class TestPlugin : ITestPlugin, IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose()
            => IsDisposed = true;
    }

    public sealed class GatedPlugin : IDisposable
    {
        public static TaskCompletionSource<Unit> WhenStarted { get; } = TaskCompletionSourceExt.New<Unit>();
        public static ManualResetEventSlim WhenAllowed { get; } = new();

        public bool IsDisposed { get; private set; }

        public GatedPlugin(IPluginInfoProvider.Query _)
        { }

        public GatedPlugin(IPluginHost _)
        {
            WhenStarted.TrySetResult(default);
            WhenAllowed.Wait(TimeSpan.FromSeconds(10));
        }

        public void Dispose()
            => IsDisposed = true;
    }

    public sealed class FailingPlugin
    {
        public FailingPlugin(IPluginInfoProvider.Query _)
        { }

        public FailingPlugin(IPluginHost _)
            => throw new InvalidOperationException("Test");
    }

    private sealed class TestPluginFinder(FileSystemPluginFinder.Options settings)
        : FileSystemPluginFinder(settings, new PluginInfoProvider())
    {
        public string[] GetAssemblyNames()
            => GetPluginAssemblyNames().Select(x => x.FileName.Value).ToArray();

        public FilePath ResolveCacheDir()
            => GetCacheDir();
    }
}
