using ActualLab.Fusion.Blazor;
using ActualLab.Versioning;

namespace ActualLab.Fusion.Tests.Blazor;

public class ParameterComparerTest
{
    private static readonly Item A1 = new(1, "a", 1);
    private static readonly Item A1Copy = new(1, "a", 1);
    private static readonly Item A2 = new(1, "a", 2);
    private static readonly Item B1 = new(2, "b", 1);

    public static TheoryData<string, object?, object?, bool> Cases => new() {
        { "ById", A1, A1Copy, true },
        { "ById", A1, A2, true },
        { "ById", A1, B1, false },
        { "ById", null, null, true },
        { "ById", A1, null, false },
        { "ById", null, A1, false },
        { "ByIdAndVersion", A1, A1Copy, true },
        { "ByIdAndVersion", A1, A2, false },
        { "ByIdAndVersion", A1, new Item(2, "b", 1), false },
        { "ByIdAndVersion", null, A1, false },
        { "ByUuid", A1, A2, true },
        { "ByUuid", A1, B1, false },
        { "ByUuid", A1, null, false },
        { "ByUuidAndVersion", A1, A1Copy, true },
        { "ByUuidAndVersion", A1, A2, false },
        { "ByUuidAndVersion", A1, B1, false },
        { "ByUuidAndVersion", null, null, true },
        { "ByVersion", A1, B1, true },
        { "ByVersion", A1, A2, false },
        { "ByVersion", A1, null, false },
        { "ByValue", A1, A1Copy, true },
        { "ByValue", A1, A2, false },
        { "ByRef", A1, A1, true },
        { "ByRef", A1, A1Copy, false },
        { "ByNone", A1, B1, true },
        { "ByNone", A1, null, true },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void AreEqualShouldFollowComparerSemantics(
        string comparerName, object? oldValue, object? newValue, bool expected)
    {
        var comparer = GetComparer(comparerName);

        // act
        var areEqual = comparer.AreEqual(oldValue, newValue);

        // assert
        areEqual.Should().Be(expected);
    }

    [Fact]
    public void AttributeAndModeExtShouldExposeConfiguration()
    {
        // act
        var attribute = new ParameterComparerAttribute(typeof(ByRefParameterComparer));
        var componentAttribute = new FusionComponentAttribute(ParameterComparisonMode.Standard);

        // assert
        attribute.ComparerType.Should().Be(typeof(ByRefParameterComparer));
        componentAttribute.ParameterComparisonMode.Should().Be(ParameterComparisonMode.Standard);
        ParameterComparisonMode.Inherited.NullIfInherited().Should().BeNull();
        ParameterComparisonMode.Custom.NullIfInherited().Should().Be(ParameterComparisonMode.Custom);
        ParameterComparisonMode.Standard.NullIfInherited().Should().Be(ParameterComparisonMode.Standard);
    }

    // Private methods

    private static ParameterComparer GetComparer(string name)
        => name switch {
            "ById" => ByIdParameterComparer<long>.Instance,
            "ByIdAndVersion" => ByIdAndVersionParameterComparer<long, long>.Instance,
            "ByUuid" => ByUuidParameterComparer.Instance,
            "ByUuidAndVersion" => ByUuidAndVersionParameterComparer<long>.Instance,
            "ByVersion" => ByVersionParameterComparer<long>.Instance,
            "ByValue" => ByValueParameterComparer.Instance,
            "ByRef" => ByRefParameterComparer.Instance,
            "ByNone" => ByNoneParameterComparer.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    // Nested types

    public sealed record Item(long Id, string Uuid, long Version) : IHasId<long>, IHasUuid, IHasVersion<long>;
}
