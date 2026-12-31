using ActualLab.Fusion.Blazor;
using Microsoft.AspNetCore.Components;

namespace ActualLab.Fusion.Tests.Blazor;

public class ComponentInfoTest
{
    [Fact]
    public void GetShouldCacheInfoPerComponentType()
    {
        // act
        var info1 = ComponentInfo.Get(typeof(SampleComponent));
        var info2 = ComponentInfo.Get(typeof(SampleComponent));

        // assert
        info1.Should().BeSameAs(info2);
        info1.Type.Should().Be(typeof(SampleComponent));
    }

    [Fact]
    public void GetShouldDescribeParameters()
    {
        // act
        var info = ComponentInfo.Get(typeof(SampleComponent));

        // assert
        info.Parameters.Keys.Should().BeEquivalentTo(
            nameof(SampleComponent.Count),
            nameof(SampleComponent.Item),
            nameof(SampleComponent.Theme),
            nameof(SampleComponent.Attributes));
        info.HasCustomParameterComparers.Should().BeTrue();
        info.ParameterComparisonMode.Should().Be(ParameterComparisonMode.Custom);

        var count = info.Parameters[nameof(SampleComponent.Count)];
        count.IsCascading.Should().BeFalse();
        count.Comparer.Should().BeOfType<DefaultParameterComparer>();

        var item = info.Parameters[nameof(SampleComponent.Item)];
        item.Comparer.Should().BeOfType<ByRefParameterComparer>();

        var theme = info.Parameters[nameof(SampleComponent.Theme)];
        theme.IsCascading.Should().BeTrue();
        theme.CascadingParameterName.Should().Be("AppTheme");

        info.Parameters[nameof(SampleComponent.Attributes)].IsCapturingUnmatchedValues.Should().BeTrue();
    }

    [Fact]
    public void GetShouldInheritParametersAndComparisonMode()
    {
        // act
        var info = ComponentInfo.Get(typeof(DerivedComponent));

        // assert
        info.Parameters.Keys.Should().Contain([nameof(SampleComponent.Count), nameof(DerivedComponent.Extra)]);
        info.HasCustomParameterComparers.Should().BeTrue();
        info.ParameterComparisonMode.Should().Be(ParameterComparisonMode.Custom);
        ComponentInfo.Get(typeof(StandardComponent)).ParameterComparisonMode
            .Should().Be(ParameterComparisonMode.Standard);
    }

    [Fact, Regression]
    public void OverriddenParameterShouldReplaceInheritedOne()
    {
        // act
        var info = ComponentInfo.Get(typeof(OverridingComponent));

        // assert
        info.Parameters.Keys.Should().Equal(nameof(OverridableComponent.Item));
        info.Parameters[nameof(OverridableComponent.Item)].Comparer.Should().BeOfType<DefaultParameterComparer>();
        info.HasCustomParameterComparers.Should().BeFalse();
        ComponentInfo.Get(typeof(OverridableComponent)).HasCustomParameterComparers.Should().BeTrue();
    }

    [Fact]
    public void GetShouldRejectNonComponentTypes()
    {
        // act
        var get = () => ComponentInfo.Get(typeof(string));

        // assert
        get.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ShouldSetParametersShouldUseCustomComparers()
    {
        // arrange
        var item = new object();
        var component = new SampleComponent();
        var info = ComponentInfo.Get(typeof(SampleComponent));
        info.Parameters[nameof(SampleComponent.Count)].Setter.Invoke(component, 1);
        info.Parameters[nameof(SampleComponent.Item)].Setter.Invoke(component, item);

        // act
        var sameValues = info.ShouldSetParameters(component, ParameterView.FromDictionary(
            new Dictionary<string, object?>(StringComparer.Ordinal) {
                [nameof(SampleComponent.Count)] = 1,
                [nameof(SampleComponent.Item)] = item,
            }));
        var otherItem = info.ShouldSetParameters(component, ParameterView.FromDictionary(
            new Dictionary<string, object?>(StringComparer.Ordinal) {
                [nameof(SampleComponent.Item)] = new object(),
            }));
        var unknownParameter = info.ShouldSetParameters(component, ParameterView.FromDictionary(
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["Unknown"] = 1 }));

        // assert
        sameValues.Should().BeFalse();
        otherItem.Should().BeTrue();
        unknownParameter.Should().BeTrue();
    }

    [Fact]
    public void ShouldSetParametersShouldAlwaysBeTrueInStandardMode()
    {
        // arrange
        var item = new object();
        var component = new StandardComponent();
        var info = ComponentInfo.Get(typeof(StandardComponent));
        info.Parameters[nameof(StandardComponent.Item)].Setter.Invoke(component, item);

        // act
        var shouldSet = info.ShouldSetParameters(component, ParameterView.FromDictionary(
            new Dictionary<string, object?>(StringComparer.Ordinal) {
                [nameof(StandardComponent.Item)] = item,
            }));

        // assert
        shouldSet.Should().BeTrue();
    }

    // Nested types

    [FusionComponent(ParameterComparisonMode.Custom)]
    public class SampleComponent : ComponentBase
    {
        [Parameter]
        public int Count { get; set; }
        [Parameter, ParameterComparer(typeof(ByRefParameterComparer))]
        public object? Item { get; set; }
        [CascadingParameter(Name = "AppTheme")]
        public string? Theme { get; set; }
        [Parameter(CaptureUnmatchedValues = true)]
        public Dictionary<string, object>? Attributes { get; set; }
        public string? NotAParameter { get; set; }
    }

    public sealed class DerivedComponent : SampleComponent
    {
        [Parameter]
        public string? Extra { get; set; }
    }

    public class OverridableComponent : ComponentBase
    {
        [Parameter, ParameterComparer(typeof(ByRefParameterComparer))]
        public virtual object? Item { get; set; }
    }

    public sealed class OverridingComponent : OverridableComponent
    {
        [Parameter, ParameterComparer(typeof(DefaultParameterComparer))]
        public override object? Item { get; set; }
    }

    [FusionComponent(ParameterComparisonMode.Standard)]
    public sealed class StandardComponent : ComponentBase
    {
        [Parameter, ParameterComparer(typeof(ByRefParameterComparer))]
        public object? Item { get; set; }
    }
}
