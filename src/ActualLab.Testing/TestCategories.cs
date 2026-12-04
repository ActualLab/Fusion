using Xunit.Abstractions;
using Xunit.Sdk;

namespace ActualLab.Testing;

/// <summary>
/// Values of the "Category" trait used to group tests into test-run slices.
/// The typed attributes below set them; filter with <c>--filter "Category!=Slow"</c>, etc.
/// </summary>
public static class TestCategories
{
    public const string TraitName = "Category";

    public const string Smoke = nameof(Smoke);
    public const string TimeSensitive = "TimeSensitiveTests";
    public const string Slow = nameof(Slow);
    public const string Stress = nameof(Stress);
    public const string Performance = "PerformanceTests";
    public const string Regression = nameof(Regression);
    public const string RequiresDb = nameof(RequiresDb);
    public const string RequiresRedis = nameof(RequiresRedis);
    public const string RequiresNode = nameof(RequiresNode);
}

/// <summary>
/// A base for attributes that add one or more values of the "Category" trait to a test class or method.
/// Subclasses must carry the same <see cref="TraitDiscovererAttribute"/> - xUnit doesn't inherit it.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public abstract class TestCategoryAttribute : Attribute, ITraitAttribute
{
    public abstract IEnumerable<string> Categories { get; }
}

// Deterministic, but takes >= 5 s; skipped in the "quick" test mode.
[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class SlowAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.Slow];
}

// Probabilistic: random schedules, connection disruptors, races; skipped in the "quick" test mode.
[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class StressAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.Stress];
}

// Pins a specific past defect: such tests are never merged, parameterized, or rewritten.
[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class RegressionAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.Regression];
}

[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class SmokeAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.Smoke];
}

[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class PerformanceAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.Performance];
}

// Needs an external database server; dbKind (e.g. "PostgreSql") adds a "RequiresDb.<dbKind>" value.
[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class RequiresDbAttribute(string dbKind = "") : TestCategoryAttribute
{
    public string DbKind { get; } = dbKind;

    public override IEnumerable<string> Categories
        => DbKind.IsNullOrEmpty()
            ? [TestCategories.RequiresDb]
            : [TestCategories.RequiresDb, $"{TestCategories.RequiresDb}.{DbKind}"];
}

[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class RequiresRedisAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.RequiresRedis];
}

[TraitDiscoverer(TestCategoryTraitDiscoverer.TypeName, TestCategoryTraitDiscoverer.AssemblyName)]
public sealed class RequiresNodeAttribute : TestCategoryAttribute
{
    public override IEnumerable<string> Categories => [TestCategories.RequiresNode];
}

public sealed class TestCategoryTraitDiscoverer : ITraitDiscoverer
{
    public const string TypeName = "ActualLab.Testing." + nameof(TestCategoryTraitDiscoverer);
    public const string AssemblyName = "ActualLab.Testing";

    public IEnumerable<KeyValuePair<string, string>> GetTraits(IAttributeInfo traitAttribute)
    {
        var attribute = (traitAttribute as IReflectionAttributeInfo)?.Attribute;
        var categories = attribute switch {
            TestCategoryAttribute a => a.Categories,
            FullRunOnlyFact or FullRunOnlyTheory => [TestCategories.Performance],
            _ => [],
        };
        foreach (var category in categories)
            yield return new(TestCategories.TraitName, category);
    }
}
