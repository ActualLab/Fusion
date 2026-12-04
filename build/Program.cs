using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Bullseye;
using CliWrap;
using CliWrap.Buffered;
using ActualLab;
using ActualLab.IO;
using static Bullseye.Targets;

namespace Build;

#pragma warning disable CA1861

// DragonFruit isn't the best option here (e.g. currently it doesn't support aliases),
// but it does the job.
internal static class Program
{
    /// <summary>Build project for this repository.</summary>
    /// <param name="arguments">A list of targets to run or list.</param>
    /// <param name="clear">Clear the console before execution.</param>
    /// <param name="dryRun">Do a dry run without executing actions.</param>
    /// <param name="host">Force the mode for a specific host environment (normally auto-detected).</param>
    /// <param name="listDependencies">List all (or specified) targets and dependencies, then exit.</param>
    /// <param name="listInputs">List all (or specified) targets and inputs, then exit.</param>
    /// <param name="listTargets">List all (or specified) targets, then exit.</param>
    /// <param name="listTree">List all (or specified) targets and dependency trees, then exit.</param>
    /// <param name="noColor">Disable colored output.</param>
    /// <param name="parallel">Run targets in parallel.</param>
    /// <param name="skipDependencies">Do not run targets' dependencies.</param>
    /// <param name="verbose">Enable verbose output.</param>
    /// <param name="cancellationToken"></param>
    /// <param name="configuration">The configuration for building</param>
    /// <param name="framework">The framework to build for</param>
    /// <param name="testScope">The scope for the "test" target: core | rpc | fusion | all</param>
    /// <param name="testMode">The mode for the "test" target: quick | fast | full</param>
    /// <param name="testFilter">An extra "dotnet test --filter" expression for the "test" target</param>
    /// <param name="testRpcFormat">The RPC wire format tests use by default (e.g. mempack6c), for the "test" target</param>
    private static async Task Main(
        string[] arguments,
        bool clear,
        bool dryRun,
        Host host,
        bool listDependencies,
        bool listInputs,
        bool listTargets,
        bool listTree,
        bool noColor,
        bool parallel,
        bool skipDependencies,
        bool verbose,
        CancellationToken cancellationToken,
        // Our own options
        string configuration = "",
        string framework = "",
        string testScope = "",
        string testMode = "",
        string testFilter = "",
        string testRpcFormat = "")
    {
        var publicBuildEnvVar = Environment.GetEnvironmentVariable("PUBLIC_BUILD")?.Trim() ?? "";
        var isPublicRelease = false;
        if (bool.TryParse(publicBuildEnvVar, out var v))
            isPublicRelease = v;
        if (int.TryParse(publicBuildEnvVar, out var vi))
            isPublicRelease = vi != 0;

        // Every solution-level command below must name the .sln explicitly: the repository root
        // also holds ActualLab.Fusion.CI.slnf, and with both present "dotnet" resolves the target
        // on its own - it ignored -p:UseMultitargeting=true and restored a single TFM, after which
        // "pack" built all 9 and failed with NETSDK1005 ("assets file doesn't have a target for ...").
        var slnPath = SetDefaults("ActualLab.Fusion.sln", isPublicRelease);
        var options = new Options {
            Clear = clear,
            DryRun = dryRun,
            Host = host,
            ListDependencies = listDependencies,
            ListInputs = listInputs,
            ListTargets = listTargets,
            ListTree = listTree,
            NoColor = noColor,
            Parallel = parallel,
            SkipDependencies = skipDependencies,
            Verbose = verbose,
        };

        var artifactsPath = FilePath.New("artifacts").FullPath;
        var nupkgPath = artifactsPath & "nupkg";
        var testOutputPath = artifactsPath & "tests" & "output";
        var dotnetExePath = TryFindDotNetExePath() ?? throw new FileNotFoundException(
            "'dotnet' command isn't found. Use DOTNET_ROOT env. var to specify the path to custom 'dotnet' tool.");

        // Multitargeting
        var multitargetingProperty = "-p:UseMultitargeting=true";

        // For Nerdbank.GitVersioning: https://github.com/dotnet/Nerdbank.GitVersioning/blob/master/doc/public_vs_stable.md
        var publicReleaseProperty = isPublicRelease ? "-p:PublicRelease=true" : "";

        Target("clean", () => {
            DeleteDir(artifactsPath);
            CreateDir(nupkgPath, true);
        });

        Target("clean-nupkg", () => {
            DeleteDir(nupkgPath);
            CreateDir(nupkgPath, true);
        });

        Target("restore-tools", async () => {
            await Cli.Wrap(dotnetExePath).WithArguments(new[] {"tool", "restore", "--ignore-failed-sources"})
                .ToConsole()
                .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        });

        Target("restore", async () => {
            await Cli.Wrap(dotnetExePath).WithArguments(args => args
                    .Add("msbuild")
                    .Add(slnPath.Value)
                    .Add("-noLogo")
                    .Add("-t:Restore")
                    .Add("-p:RestoreForce=true")
                    .Add("-p:RestoreIgnoreFailedSources=True")
                    .AddIfNonEmpty(multitargetingProperty)
                    .AddIfNonEmpty(publicReleaseProperty)
                ).ToConsole()
                .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        });

        Target("build", async () => {
            await Cli.Wrap(dotnetExePath).WithArguments(args => args
                    .Add("build")
                    .Add(slnPath.Value)
                    .Add("-noLogo")
                    .AddOption("-c", configuration)
                    .AddOption("-f", framework)
                    .Add("--no-restore")
                    .AddIfNonEmpty(multitargetingProperty)
                    .AddIfNonEmpty(publicReleaseProperty)
                )
                .ToConsole()
                .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        });

        // Technically it should depend on "build" target, but such a setup fails
        // due to https://github.com/dotnet/orleans/issues/6073 ,
        // that's why we make "pack" to run "build" too here
        Target("pack", ["clean", "restore"], async () => {
            await Cli.Wrap(dotnetExePath).WithArguments(args => args
                    .Add("pack")
                    .Add(slnPath.Value)
                    .Add("-noLogo")
                    .AddOption("-c", configuration)
                    .AddOption("-f", framework)
                    .AddIfNonEmpty(multitargetingProperty)
                    .AddIfNonEmpty(publicReleaseProperty)
                )
                .ToConsole()
                .ExecuteAsync(cancellationToken).ConfigureAwait(false);
        });

        Target("publish", ["clean-nupkg", "pack"], async () => {
            const string feed = "https://api.nuget.org/v3/index.json";
            var nugetApiKey = Environment.GetEnvironmentVariable("ActualChat_NuGet_API_Key") ?? "";
            if (string.IsNullOrWhiteSpace(nugetApiKey))
                throw new InvalidOperationException("ActualChat_NuGet_API_Key env. var isn't set.");

            var nupkgPaths = Directory
                .EnumerateFiles(nupkgPath.FullPath, "*.nupkg", SearchOption.TopDirectoryOnly)
                .Select(FilePath.New)
                .ToArray();
            foreach (var nupkgPath in nupkgPaths) {
                // No validation: the exception it throws includes the command line, i.e. the API key
                var result = await Cli.Wrap(dotnetExePath).WithArguments(new string[] {
                        "nuget",
                        "push",
                        nupkgPath,
                        "--force-english-output",
                        "--timeout", "300",
                        "--api-key", nugetApiKey,
                        "--source", feed,
                        "--skip-duplicate"
                    })
                    .WithValidation(CommandResultValidation.None)
                    .ToConsole()
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (!result.IsSuccess)
                    throw new InvalidOperationException(
                        $"'dotnet nuget push {nupkgPath.FileName}' failed with exit code {result.ExitCode}.");
            }
        });

        Target("coverage", ["build"], async () => {
            CreateDir(testOutputPath);
            var cmd = await Cli.Wrap(dotnetExePath)
                .WithArguments(args => args
                    .Add("test")
                    .Add("--nologo")
                    .Add("--no-restore")
                    .Add("--blame")
                    .Add("--collect:\"XPlat Code Coverage\"")
                    .AddOption("--filter", GetUnavailableServicesFilter(printExclusions: true))
                    .Add("--results-directory").Add(testOutputPath)
                    .AddOption("-c", configuration)
                    .AddOption("-f", framework)
                    .AddIfNonEmpty(multitargetingProperty)
                    .Add("--")
                    .Add("DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=json,cobertura")
                ).ToConsole()
                .ExecuteBufferedAsync(cancellationToken)
                .ConfigureAwait(false);

            MoveCoverageOutputFiles(testOutputPath);

            // Removes all files in inner folders, workaround for https://github.com/microsoft/vstest/issues/2334
            foreach (var path in Directory.EnumerateDirectories(testOutputPath).Select(FilePath.New))
                DeleteDir(path);
        });

        // Runs tests split into parallel groups; see tests/README.md.
        // Usage: dotnet run --project build -- test [--test-scope core|interception|rpc|redis|fusion|all]
        //   [--test-mode quick|fast|full] [--test-filter <expr>] [--test-rpc-format <key>]
        // (or Run-Tests.cmd in the repository root)
        Target("test", async () => {
            var scope = testScope.IsNullOrEmpty() ? "all" : testScope.ToLowerInvariant();
            var mode = testMode.IsNullOrEmpty() ? "fast" : testMode.ToLowerInvariant();
            TestProject[] allProjects = [
                new("core", "ActualLab.Core.Tests", HasTimeSensitiveTests: true, HasPerformanceTests: true),
                new("interception", "ActualLab.Interception.Tests", HasTimeSensitiveTests: false, HasPerformanceTests: true),
                new("rpc", "ActualLab.Rpc.Tests", HasTimeSensitiveTests: true, HasPerformanceTests: true),
                new("redis", "ActualLab.Redis.Tests", HasTimeSensitiveTests: true, HasPerformanceTests: false),
                new("fusion", "ActualLab.Fusion.Tests", HasTimeSensitiveTests: true, HasPerformanceTests: true),
                new("mesh", "ActualLab.Fusion.Mesh.Tests", HasTimeSensitiveTests: true, HasPerformanceTests: false),
            ];
            var projects = scope == "all" ? allProjects : allProjects.Where(p => p.Name == scope).ToArray();
            if (projects.Length == 0)
                throw new InvalidOperationException(
                    $"Unknown test scope: '{scope}'. Use {string.Join(", ", allProjects.Select(p => p.Name))}, or all.");
            if (mode is not ("quick" or "fast" or "full"))
                throw new InvalidOperationException($"Unknown test mode: '{mode}'. Use quick, fast, or full.");

            var conf = configuration.IsNullOrEmpty() ? "Debug" : configuration;
            var fw = framework.IsNullOrEmpty() ? "net11.0" : framework;
            var runsPath = artifactsPath & "tests" & "runs" & DateTime.Now.ToString("yyMMdd-HHmmss");
            CreateDir(runsPath, true);
            KillStaleTestHosts();

            foreach (var project in projects)
                await Cli.Wrap(dotnetExePath).WithArguments(args => args
                        .Add("build").Add(project.Path)
                        .AddOption("-c", conf)
                        .AddOption("-f", fw)
                    ).ToConsole()
                    .ExecuteAsync(cancellationToken).ConfigureAwait(false);

            var unavailableServicesFilter = GetUnavailableServicesFilter(printExclusions: true);
            const string notTs = "Category!=TimeSensitiveTests";
            const string notPerf = "Category!=PerformanceTests";
            var notHeavy = mode == "quick" ? "&Category!=Slow&Category!=Stress" : "";

            // Phase A: parallel processes, no time-sensitive or performance tests
            var phaseA = projects
                .Select(p => new TestGroup(p.Name, p.Path, $"{notTs}&{notPerf}{notHeavy}"))
                .ToList();
            // Phase B: the time-sensitive slice of each project; the collection runs sequentially
            // within its process, and the processes of different projects run concurrently
            var phaseB = projects
                .Where(p => p.HasTimeSensitiveTests)
                .Select(p => new TestGroup($"{p.Name}-ts", p.Path, $"Category=TimeSensitiveTests&{notPerf}{notHeavy}",
                    IsEmptyAllowed: mode == "quick"))
                .ToList();
            // Phase C: performance tests and benchmarks, sequentially and exclusively.
            // Most of them are FullRunOnly, i.e. they're reported as skipped outside of the full mode.
            var phaseC = mode == "quick"
                ? []
                : projects
                    .Where(p => p.HasPerformanceTests)
                    .Select(p => new TestGroup($"{p.Name}-perf", p.Path, "Category=PerformanceTests"))
                    .ToList();

            var startedAt = Stopwatch.StartNew();
            Console.WriteLine($"Phase A - parallel runners: {string.Join(", ", phaseA.Select(g => g.Name))}");
            var results = (await Task.WhenAll(phaseA.Select(RunTestGroup)).ConfigureAwait(false)).ToList();
            Console.WriteLine($"Phase B - concurrent time-sensitive runners: {string.Join(", ", phaseB.Select(g => g.Name))}");
            results.AddRange(await Task.WhenAll(phaseB.Select(RunTestGroup)).ConfigureAwait(false));
            if (phaseC.Count != 0) {
                Console.WriteLine($"Phase C - exclusive performance runners: {string.Join(", ", phaseC.Select(g => g.Name))}");
                foreach (var group in phaseC)
                    results.Add(await RunTestGroup(group).ConfigureAwait(false));
            }

            Console.WriteLine();
            Console.WriteLine($"Scope: {scope}, mode: {mode}{(testRpcFormat.IsNullOrEmpty() ? "" : $", RPC format: {testRpcFormat}")}, total time: {startedAt.Elapsed.TotalSeconds:F0}s, logs: {runsPath}");
            foreach (var result in results)
                Console.WriteLine($"  {result}");
            ReportSlowTests(runsPath, mode);
            var failedTests = results.SelectMany(r => r.FailedTests).ToArray();
            if (failedTests.Length != 0) {
                Console.WriteLine("Failed tests:");
                foreach (var failedTest in failedTests)
                    Console.WriteLine($"  {failedTest}");
            }
            if (results.Any(r => !r.IsPassed))
                throw new InvalidOperationException("Some tests failed, a test runner crashed, or a group ran no tests.");

            return;

            async Task<TestGroupResult> RunTestGroup(TestGroup group) {
                var logPath = runsPath & $"{group.Name}.log";
                var filter = testFilter.IsNullOrEmpty() ? group.Filter : $"({group.Filter})&({testFilter})";
                if (!unavailableServicesFilter.IsNullOrEmpty())
                    filter = $"({filter})&{unavailableServicesFilter}";
                var groupStartedAt = Stopwatch.StartNew();
                var result = await Cli.Wrap(dotnetExePath).WithArguments(args => args
                        .Add("test").Add(group.Project)
                        .AddOption("-c", conf)
                        .AddOption("-f", fw)
                        .Add("--no-build")
                        .Add("--filter").Add(filter)
                        .Add("--logger").Add($"trx;LogFileName={group.Name}.trx")
                        .Add("--results-directory").Add(runsPath)
                        // A test that never completes (e.g. an RPC call awaiting a connection that
                        // never happens) would otherwise wedge the whole run indefinitely. This turns
                        // it into a reported failure plus a dump naming the test.
                        .Add("--blame-hang")
                        .Add("--blame-hang-timeout").Add(mode == "full" ? "15m" : "5m")
                        .Add("--blame-hang-dump-type").Add("full")
                    )
                    .WithEnvironmentVariables(e => {
                        if (mode == "full")
                            e.Set("ActualLab_FullTestRun", "1");
                        if (!testRpcFormat.IsNullOrEmpty())
                            e.Set("ActualLab_Tests_RpcFormat", testRpcFormat);
                    })
                    .WithValidation(CommandResultValidation.None)
                    .WithStandardOutputPipe(PipeTarget.ToFile(logPath))
                    .WithStandardErrorPipe(PipeTarget.ToFile(runsPath & $"{group.Name}.err.log"))
                    .ExecuteAsync(cancellationToken).ConfigureAwait(false);
                var isEmptyAllowed = group.IsEmptyAllowed || !testFilter.IsNullOrEmpty();
                var groupResult = TestGroupResult.Parse(group.Name, result.ExitCode, groupStartedAt.Elapsed, logPath, isEmptyAllowed);
                Console.WriteLine($"  {groupResult}");
                return groupResult;
            }
        });

        Target("default", ["build"]);

        try {
            // RunTargetsAndExitAsync hangs Target on Ctrl+C
            await RunTargetsWithoutExitingAsync(arguments, options, messageOnly: ex => ex is OperationCanceledException).ConfigureAwait(false);
        }
        catch (TargetFailedException tfe) {
            if (tfe.InnerException is OperationCanceledException oce) {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine(oce.Message);
                Console.ResetColor();
            }
        }
        catch (Exception e) {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Unhandled exception: {e}");
            Console.ResetColor();
        }
    }

    private static FilePath SetDefaults(string solutionName, bool isPublicRelease)
    {
        var slnPath = FindNearest(Environment.CurrentDirectory, solutionName)
            ?? FindNearest(FilePath.New(Assembly.GetExecutingAssembly().Location).DirectoryPath, solutionName)
            ?? throw new InvalidOperationException($"Can't find '{solutionName}'.");

        Environment.CurrentDirectory = slnPath.DirectoryPath;
        Environment.SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_SVCUTIL_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_SKIP_FIRST_TIME_EXPERIENCE", "1");
        Environment.SetEnvironmentVariable("DOTNET_NOLOGO", "1");
        Environment.SetEnvironmentVariable("POWERSHELL_TELEMETRY_OPTOUT", "1");
        Environment.SetEnvironmentVariable("POWERSHELL_UPDATECHECK_OPTOUT", "1");
        Environment.SetEnvironmentVariable("DOTNET_CLI_UI_LANGUAGE", "en");
        Environment.SetEnvironmentVariable("PUBLIC_BUILD", isPublicRelease ? "1" : "");
        return slnPath;
    }

    static void MoveCoverageOutputFiles(FilePath testOutputPath)
    {
        // Moves coverage reports from GUID folders to the output path. A workaround for:
        // - https://github.com/microsoft/vstest/issues/2378
        // - https://github.com/microsoft/vstest/issues/2334
        var dirPaths = (
            from dirPath in Directory.EnumerateDirectories(testOutputPath).Select(FilePath.New)
            let createTime = Directory.GetCreationTime(dirPath)
            orderby createTime
            select dirPath
        ).ToArray();
        var dirIndex = 1;
        foreach (var dirPath in dirPaths) {
            var dirName = dirPath.FileName;
            foreach (var filePath in Directory.EnumerateFiles(dirPath, "coverage.*").Select(FilePath.New).ToArray()) {
                var newFilePath = testOutputPath & $"{dirIndex}-{filePath.FileName}";
                Console.WriteLine($"Moving: {filePath} -> {newFilePath}");
                File.Move(filePath, newFilePath, true);
            }
            DeleteDir(dirPath);
            dirIndex++;
        }
    }

    // In "quick" mode every test that is still running is supposed to be fast, so anything slower
    // than SlowTestThreshold lacks a [Slow] / [Stress] marker; other modes just list the slowest tests.
    private static void ReportSlowTests(FilePath runsPath, string mode)
    {
        var slowTestThreshold = TimeSpan.FromSeconds(5);
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var tests = Directory.EnumerateFiles(runsPath, "*.trx")
            .SelectMany(path => {
                var group = Path.GetFileNameWithoutExtension(path);
                return XDocument.Load(path).Descendants(ns + "UnitTestResult")
                    .Select(r => (
                        Group: group,
                        Name: (string?)r.Attribute("testName") ?? "",
                        Duration: TimeSpan.TryParse((string?)r.Attribute("duration"), CultureInfo.InvariantCulture, out var d)
                            ? d : TimeSpan.Zero));
            })
            .OrderByDescending(t => t.Duration)
            .ToList();
        if (mode == "quick") {
            var slowTests = tests.Where(t => t.Duration >= slowTestThreshold).ToList();
            if (slowTests.Count == 0)
                return;

            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"Tests slower than {slowTestThreshold.TotalSeconds:F0}s - mark them [Slow] or [Stress]:");
            Console.ResetColor();
            foreach (var t in slowTests)
                Console.WriteLine($"  {t.Duration.TotalSeconds,6:F1}s [{t.Group}] {t.Name}");
            return;
        }

        Console.WriteLine("Slowest tests:");
        foreach (var t in tests.Take(10))
            Console.WriteLine($"  {t.Duration.TotalSeconds,6:F1}s [{t.Group}] {t.Name}");
    }

    // Tests marked [RequiresDb(kind)] / [RequiresRedis] fail when their service is down, so they're excluded.
    // The DB rules mirror FusionTestDbTypeExt.IsAvailable in tests/ActualLab.Fusion.Tests/FusionTestDbType.cs.
    private static string GetUnavailableServicesFilter(bool printExclusions)
    {
        var isBuildAgent = !(Environment.GetEnvironmentVariable("GITHUB_RUN_ID") ?? "").IsNullOrEmpty()
            || Version.TryParse(Environment.GetEnvironmentVariable("TEAMCITY_VERSION") ?? "", out _);
        var enabledDbTypes = (Environment.GetEnvironmentVariable("ActualLab_Tests_DbTypes") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        (string Kind, int Port)[] dbTypes = [("Sqlite", 0), ("PostgreSql", 5432), ("MariaDb", 3306), ("SqlServer", 1433)];
        var excluded = new List<string>();
        foreach (var (kind, port) in dbTypes) {
            var isAvailable = enabledDbTypes.Count != 0 ? enabledDbTypes.Contains(kind)
                : isBuildAgent ? false
                : port == 0 || CanConnect(port);
            if (!isAvailable)
                excluded.Add($"RequiresDb.{kind}");
        }
        if (!CanConnect(6379))
            excluded.Add("RequiresRedis");
        if (printExclusions && excluded.Count != 0)
            Console.WriteLine($"Unavailable services, excluded categories: {string.Join(", ", excluded)}");
        return string.Join("&", excluded.Select(x => $"Category!={x}"));

        static bool CanConnect(int port) {
            try {
                using var client = new System.Net.Sockets.TcpClient();
                return client.ConnectAsync("127.0.0.1", port).Wait(250);
            }
            catch {
                return false;
            }
        }
    }

    private static void KillStaleTestHosts()
    {
        // Test hosts sometimes survive a test run; they hold DLL locks that fail the next build.
        // Only the current repo/worktree's test hosts are killed here.
        foreach (var process in Process.GetProcessesByName("testhost")) {
            try {
                var path = process.MainModule?.FileName ?? "";
                if (!path.StartsWith(Environment.CurrentDirectory, StringComparison.OrdinalIgnoreCase))
                    continue;

                Console.WriteLine($"Killing stale testhost: {process.Id} ({path})");
                process.Kill();
                process.WaitForExit(5000);
            }
            catch {
                // Intended: the process may be gone already, or its module info may be inaccessible
            }
            finally {
                process.Dispose();
            }
        }
    }

    private static FilePath? FindNearest(FilePath basePath, string fileName)
    {
        var path = basePath.ToAbsolute();
        while (true) {
            if (File.Exists(path & fileName))
                return path & fileName;
            var nextPath = (path & "..").FullPath;
            if (nextPath == path)
                return null;
            path = nextPath;
        }
    }


    private static FilePath? TryFindDotNetExePath()
    {
        var dotnetExe = "dotnet";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            dotnetExe += ".exe";

        var mainModulePath = FilePath.New(Process.GetCurrentProcess().MainModule?.FileName);
        if (!mainModulePath.Value.IsNullOrEmpty() && mainModulePath.FileName.Value.Equals(dotnetExe, StringComparison.OrdinalIgnoreCase))
            return mainModulePath;

        var dotnetRoot = FilePath.New(Environment.GetEnvironmentVariable("DOTNET_ROOT"));
        if (!dotnetRoot.Value.IsNullOrEmpty())
            return dotnetRoot & dotnetExe;

        return FindInPath(dotnetExe);
    }

    private static FilePath? FindInPath(string fileName)
    {
        var paths = Environment.GetEnvironmentVariable("PATH");
        if (paths is null)
            return null;

        foreach (var path in paths.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) {
            var fullPath = FilePath.New(path) & fileName;
            if (File.Exists(fullPath))
                return fullPath;
        }
        return null;
    }

    private static bool CreateDir(FilePath path, bool failOnError = false)
    {
        if (Directory.Exists(path))
            return true;
        Console.WriteLine($"Creating Directory: {path}");
        try {
            Directory.CreateDirectory(path);
            return true;
        }
        catch {
            if (failOnError)
                throw;
            return false;
        }
    }

    private static bool DeleteDir(FilePath path, bool failOnError = false)
    {
        if (!Directory.Exists(path))
            return true;
        Console.WriteLine($"Deleting Directory: {path}");
        try {
            Directory.Delete(path, true);
            return true;
        }
        catch {
            if (failOnError)
                throw;
            return false;
        }
    }

    // Nested types

    private sealed record TestProject(string Name, string ProjectName, bool HasTimeSensitiveTests, bool HasPerformanceTests)
    {
        public FilePath Path => FilePath.New("tests") & ProjectName & $"{ProjectName}.csproj";
    }

    private sealed record TestGroup(string Name, FilePath Project, string Filter, bool IsEmptyAllowed = false);

    private sealed record TestGroupResult(
        string Name, int ExitCode, TimeSpan Elapsed,
        int Passed, int Failed, int Skipped, string[] FailedTests, bool IsEmptyAllowed)
    {
        public bool IsEmpty => Passed + Failed + Skipped == 0;
        public bool IsPassed => ExitCode == 0 && Failed == 0 && (IsEmptyAllowed || !IsEmpty);

        public static TestGroupResult Parse(
            string name, int exitCode, TimeSpan elapsed, FilePath logPath, bool isEmptyAllowed)
        {
            var text = File.Exists(logPath) ? File.ReadAllText(logPath) : "";
            var summary = Regex.Match(text, @"(?:Passed|Failed|Skipped)!\s+-\s+Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+)");
            var failedTests = Regex.Matches(text, @"^\s+Failed (.+?) \[", RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToArray();
            return summary.Success
                ? new(name, exitCode, elapsed,
                    int.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture),
                    int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(summary.Groups[3].Value, CultureInfo.InvariantCulture),
                    failedTests, isEmptyAllowed)
                : new(name, exitCode, elapsed, 0, 0, 0, failedTests, isEmptyAllowed);
        }

        public override string ToString()
            => $"{Name,-11} : {(IsPassed ? "OK    " : "FAILED")} - " +
                $"failed: {Failed}, passed: {Passed}, skipped: {Skipped}, time: {Elapsed.TotalSeconds:F0}s" +
                (IsEmpty && !IsEmptyAllowed ? " - NO TESTS RAN" : "");
    }
}
