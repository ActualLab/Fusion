using ActualLab.Testing.Collections;

namespace ActualLab.Tests;

// xUnit 2 honors [CollectionDefinition] only in the test assembly itself, so the definitions in
// ActualLab.Testing.Collections name these collections but can't make them run exclusively.
// tests/Directory.Build.props compiles this file into every *.Tests project to do that.

[CollectionDefinition(nameof(TimeSensitiveTests), DisableParallelization = true)]
public sealed class TimeSensitiveTestsDefinition;

[CollectionDefinition(nameof(PerformanceTests), DisableParallelization = true)]
public sealed class PerformanceTestsDefinition;

// ComputedRegistry.InvalidateEverything is process-wide: next to other tests it invalidates their computed values
// too, e.g. a TypeScript e2e server's. TestCategorizationChecker finds such tests and requires this collection.
[CollectionDefinition(nameof(InvalidateEverythingTests), DisableParallelization = true)]
public sealed class InvalidateEverythingTests;
