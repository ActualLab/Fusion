using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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
    /// <param name="testMode">The mode for the "test" target: fast | full</param>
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
        string testMode = "")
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
        // Usage: dotnet run --project build -- test [--test-scope core|rpc|fusion|all] [--test-mode fast|full]
        // (or Run-Tests.cmd / Run-Tests.ps1 in the repository root)
        Target("test", async () => {
            var scope = testScope.IsNullOrEmpty() ? "all" : testScope.ToLowerInvariant();
            var mode = testMode.IsNullOrEmpty() ? "fast" : testMode.ToLowerInvariant();
            if (scope is not ("core" or "rpc" or "fusion" or "all"))
                throw new InvalidOperationException($"Unknown test scope: '{scope}'. Use core, rpc, fusion, or all.");
            if (mode is not ("fast" or "full"))
                throw new InvalidOperationException($"Unknown test mode: '{mode}'. Use fast or full.");

            var conf = configuration.IsNullOrEmpty() ? "Debug" : configuration;
            var fw = framework.IsNullOrEmpty() ? "net11.0" : framework;
            var coreProject = FilePath.New("tests") & "ActualLab.Tests" & "ActualLab.Tests.csproj";
            var fusionProject = FilePath.New("tests") & "ActualLab.Fusion.Tests" & "ActualLab.Fusion.Tests.csproj";
            var meshProject = FilePath.New("tests") & "ActualLab.Fusion.Mesh.Tests" & "ActualLab.Fusion.Mesh.Tests.csproj";
            var runsPath = artifactsPath & "tests" & "runs" & DateTime.Now.ToString("yyMMdd-HHmmss");
            CreateDir(runsPath, true);
            KillStaleTestHosts();

            // Building ActualLab.Fusion.Tests builds ActualLab.Tests too (it's a project reference)
            var buildProjects = scope is "core" or "rpc" ? [coreProject] : new[] { fusionProject, meshProject };
            foreach (var buildProject in buildProjects)
                await Cli.Wrap(dotnetExePath).WithArguments(args => args
                        .Add("build").Add(buildProject)
                        .AddOption("-c", conf)
                        .AddOption("-f", fw)
                    ).ToConsole()
                    .ExecuteAsync(cancellationToken).ConfigureAwait(false);

            var timingFilter = "Category=TimeSensitiveTests|Category=PerformanceTests";
            var phaseA = new List<TestGroup>();
            if (scope is "core" or "all")
                phaseA.Add(new("core", coreProject, "Category!=Rpc&Category!=TimeSensitiveTests&Category!=PerformanceTests"));
            if (scope is "rpc" or "all")
                phaseA.Add(new("rpc", coreProject, "Category=Rpc&Category!=TimeSensitiveTests"));
            if (scope is "fusion" or "all") {
                phaseA.Add(new("fusion", fusionProject, "Category!=TimeSensitiveTests"));
                phaseA.Add(new("mesh", meshProject, "Category!=TimeSensitiveTests"));
            }

            var phaseB = new List<TestGroup>();
            switch (scope) {
            case "all":
                phaseB.Add(new("core-ts", coreProject, timingFilter));
                break;
            case "core":
                phaseB.Add(new("core-ts", coreProject, $"({timingFilter})&Category!=Rpc"));
                break;
            case "rpc":
                phaseB.Add(new("rpc-ts", coreProject, "Category=TimeSensitiveTests&Category=Rpc"));
                break;
            }
            if (scope is "fusion" or "all") {
                phaseB.Add(new("fusion-ts", fusionProject, "Category=TimeSensitiveTests"));
                phaseB.Add(new("mesh-ts", meshProject, "Category=TimeSensitiveTests"));
            }

            var startedAt = Stopwatch.StartNew();
            Console.WriteLine($"Phase A - parallel runners: {string.Join(", ", phaseA.Select(g => g.Name))}");
            var results = (await Task.WhenAll(phaseA.Select(RunTestGroup)).ConfigureAwait(false)).ToList();
            Console.WriteLine($"Phase B - exclusive runners: {string.Join(", ", phaseB.Select(g => g.Name))}");
            foreach (var group in phaseB)
                results.Add(await RunTestGroup(group).ConfigureAwait(false));

            Console.WriteLine();
            Console.WriteLine($"Scope: {scope}, mode: {mode}, total time: {startedAt.Elapsed.TotalSeconds:F0}s, logs: {runsPath}");
            foreach (var result in results)
                Console.WriteLine($"  {result}");
            var failedTests = results.SelectMany(r => r.FailedTests).ToArray();
            if (failedTests.Length != 0) {
                Console.WriteLine("Failed tests:");
                foreach (var failedTest in failedTests)
                    Console.WriteLine($"  {failedTest}");
            }
            if (results.Any(r => !r.IsPassed))
                throw new InvalidOperationException("Some tests failed or a test runner crashed.");

            return;

            async Task<TestGroupResult> RunTestGroup(TestGroup group) {
                var logPath = runsPath & $"{group.Name}.log";
                var groupStartedAt = Stopwatch.StartNew();
                var result = await Cli.Wrap(dotnetExePath).WithArguments(args => args
                        .Add("test").Add(group.Project)
                        .AddOption("-c", conf)
                        .AddOption("-f", fw)
                        .Add("--no-build")
                        .Add("--filter").Add(group.Filter)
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
                    })
                    .WithValidation(CommandResultValidation.None)
                    .WithStandardOutputPipe(PipeTarget.ToFile(logPath))
                    .WithStandardErrorPipe(PipeTarget.ToFile(runsPath & $"{group.Name}.err.log"))
                    .ExecuteAsync(cancellationToken).ConfigureAwait(false);
                var groupResult = TestGroupResult.Parse(group.Name, result.ExitCode, groupStartedAt.Elapsed, logPath);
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

    private sealed record TestGroup(string Name, FilePath Project, string Filter);

    private sealed record TestGroupResult(
        string Name, int ExitCode, TimeSpan Elapsed,
        int Passed, int Failed, int Skipped, string[] FailedTests)
    {
        public bool IsPassed => ExitCode == 0 && Failed == 0;

        public static TestGroupResult Parse(string name, int exitCode, TimeSpan elapsed, FilePath logPath)
        {
            var text = File.Exists(logPath) ? File.ReadAllText(logPath) : "";
            var summary = Regex.Match(text, @"(?:Passed|Failed)!\s+-\s+Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+)");
            var failedTests = Regex.Matches(text, @"^\s+Failed (.+?) \[", RegexOptions.Multiline)
                .Select(m => m.Groups[1].Value)
                .Distinct()
                .ToArray();
            return summary.Success
                ? new(name, exitCode, elapsed,
                    int.Parse(summary.Groups[2].Value, CultureInfo.InvariantCulture),
                    int.Parse(summary.Groups[1].Value, CultureInfo.InvariantCulture),
                    int.Parse(summary.Groups[3].Value, CultureInfo.InvariantCulture),
                    failedTests)
                : new(name, exitCode, elapsed, 0, 0, 0, failedTests);
        }

        public override string ToString()
            => $"{Name,-9} : {(IsPassed ? "OK    " : "FAILED")} - " +
                $"failed: {Failed}, passed: {Passed}, skipped: {Skipped}, time: {Elapsed.TotalSeconds:F0}s";
    }
}
