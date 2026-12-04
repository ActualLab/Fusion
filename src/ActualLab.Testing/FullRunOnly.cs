using Xunit;
using Xunit.Sdk;

namespace ActualLab.Testing;

// Set ActualLab_FullTestRun=1 to run tests marked with these attributes -
// they're skipped by default. Use them for benchmarks, performance tests,
// and other expensive tests that don't have to run on every test pass.

[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class FullRunOnlyFact : FactAttribute, ITraitAttribute
{
    public FullRunOnlyFact()
    {
        if (!TestRunnerInfo.IsFullRun())
            Skip = "Full-run only (set ActualLab_FullTestRun=1 to run)";
    }
}

[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class FullRunOnlyTheory : TheoryAttribute, ITraitAttribute
{
    public FullRunOnlyTheory()
    {
        if (!TestRunnerInfo.IsFullRun())
            Skip = "Full-run only (set ActualLab_FullTestRun=1 to run)";
    }
}
