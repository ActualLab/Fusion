using System.Reflection;
using System.Text.RegularExpressions;
using ActualLab.Testing.Collections;
using Xunit.Sdk;

namespace ActualLab.Tests.Testing;

/// <summary>
/// Validates the test-categorization rules of tests/README.md for every test class of an assembly.
/// </summary>
public static class TestCategorizationChecker
{
    public const string InvalidateEverythingTests = nameof(InvalidateEverythingTests);

    private static readonly Regex RegressionClassNameRe = new(@"(Regression|Audit)\w*Test$", RegexOptions.Compiled);
    private static readonly Regex PerformanceSkipRe = new("Perf|Benchmark", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static List<string> GetViolations(Assembly assembly)
    {
        var violations = new List<string>();
        // xUnit 2 ignores collection definitions declared outside the test assembly
        var exclusiveCollections = assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributesData())
            .Where(d => d.AttributeType == typeof(CollectionDefinitionAttribute)
                && d.NamedArguments.Any(a => a.MemberName == nameof(CollectionDefinitionAttribute.DisableParallelization)
                    && a.TypedValue.Value is true))
            .Select(d => d.ConstructorArguments[0].Value as string)
            .ToHashSet(StringComparer.Ordinal);
        var invalidatingMethods = ProcessWideInvalidationFinder.Find(assembly);
        foreach (var name in new[] { nameof(TimeSensitiveTests), nameof(PerformanceTests), InvalidateEverythingTests })
            if (!exclusiveCollections.Contains(name))
                violations.Add($"{assembly.GetName().Name}: no [CollectionDefinition(\"{name}\", DisableParallelization = true)] "
                    + "in the assembly - include tests/Shared/TestCollectionDefinitions.cs.");
        var testClasses = assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && GetTestMethods(t).Any())
            .OrderBy(t => t.FullName, StringComparer.Ordinal);
        foreach (var type in testClasses) {
            var categories = GetClassCategories(type);
            var lostCategories = GetHiddenAncestorCategories(type, categories);
            if (lostCategories.Count != 0)
                violations.Add($"{type.FullName}: its class-level traits hide the base class categories " +
                    $"{string.Join(", ", lostCategories)}; restate them on the class.");
            var isInTimeSensitiveCollection = GetNearestAttributeData(type, typeof(CollectionAttribute))
                .Any(d => d.ConstructorArguments[0].Value as string == nameof(TimeSensitiveTests));
            var hasTimeSensitiveTrait = categories.Contains(TestCategories.TimeSensitive);
            if (isInTimeSensitiveCollection != hasTimeSensitiveTrait)
                violations.Add($"{type.FullName}: [Collection(nameof(TimeSensitiveTests))] and " +
                    "[Trait(\"Category\", nameof(TimeSensitiveTests))] must be used together.");
            if (RegressionClassNameRe.IsMatch(type.Name) && !categories.Contains(TestCategories.Regression))
                violations.Add($"{type.FullName}: a regression/audit test class must be marked [Regression].");

            var isInInvalidateEverythingCollection = GetNearestAttributeData(type, typeof(CollectionAttribute))
                .Any(d => d.ConstructorArguments[0].Value as string == InvalidateEverythingTests);
            foreach (var method in GetTestMethods(type)) {
                var isInvalidating = invalidatingMethods.Contains((method.Module, method.MetadataToken));
                if (isInvalidating && !isInInvalidateEverythingCollection)
                    violations.Add($"{type.FullName}.{method.Name}: it invalidates every computed value in the process; " +
                        $"move it to a class in [Collection(nameof({InvalidateEverythingTests}))].");
                else if (!isInvalidating && isInInvalidateEverythingCollection)
                    violations.Add($"{type.FullName}.{method.Name}: the {InvalidateEverythingTests} collection runs " +
                        "exclusively, so it's only for tests that invalidate everything; move it to a regular class.");
            }

            foreach (var method in GetTestMethods(type)) {
                var fact = method.GetCustomAttribute<FactAttribute>()!;
                if (fact is FullRunOnlyFact or FullRunOnlyTheory || fact.Skip is not { } skip)
                    continue;

                if (PerformanceSkipRe.IsMatch(skip))
                    violations.Add($"{type.FullName}.{method.Name}: a performance test must use [FullRunOnlyFact] " +
                        "or [FullRunOnlyTheory] instead of a hard Skip.");
            }
        }
        return violations;
    }

    // Private methods

    private static IEnumerable<MethodInfo> GetTestMethods(Type type)
        => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public)
            .Where(m => m.GetCustomAttribute<FactAttribute>() is not null);

    // xUnit 2 reads class-level traits from the nearest type in the base chain that declares any,
    // so a class-level trait hides every ancestor's class-level traits
    private static HashSet<string> GetClassCategories(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (HasClassTraits(t))
                return GetDeclaredCategories(t);

        return new HashSet<string>(StringComparer.Ordinal);
    }

    private static List<string> GetHiddenAncestorCategories(Type type, HashSet<string> categories)
        => EnumerateAncestors(type)
            .SelectMany(GetDeclaredCategories)
            .Where(c => !categories.Contains(c))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

    private static IEnumerable<Type> EnumerateAncestors(Type type)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            yield return t;
    }

    private static bool HasClassTraits(Type type)
        => type.GetCustomAttributes(inherit: false).OfType<ITraitAttribute>().Any();

    private static HashSet<string> GetDeclaredCategories(Type type)
    {
        var result = type.GetCustomAttributesData()
            .Where(d => d.AttributeType == typeof(TraitAttribute))
            .Select(d => (Name: d.ConstructorArguments[0].Value as string, Value: d.ConstructorArguments[1].Value as string))
            .Where(x => x.Name == TestCategories.TraitName && x.Value is not null)
            .Select(x => x.Value!)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var attribute in type.GetCustomAttributes<TestCategoryAttribute>(inherit: false))
            result.UnionWith(attribute.Categories);
        return result;
    }

    // The same nearest-type rule applies to [Collection]
    private static IEnumerable<CustomAttributeData> GetNearestAttributeData(Type type, Type attributeType)
    {
        for (var t = type; t is not null; t = t.BaseType) {
            var data = t.GetCustomAttributesData().Where(d => d.AttributeType == attributeType).ToList();
            if (data.Count != 0)
                return data;
        }
        return [];
    }
}
