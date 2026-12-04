using ActualLab.Fusion.Blazor;

namespace ActualLab.Fusion.Tests.Blazor;

public class ParameterComparerProviderTest
{
    [Theory]
    [InlineData(nameof(Sample.Explicit), typeof(ByRefParameterComparer))]
    [InlineData(nameof(Sample.Enum), typeof(ByValueParameterComparer))]
    [InlineData(nameof(Sample.Symbol), typeof(ByValueParameterComparer))]
    [InlineData(nameof(Sample.Moment), typeof(ByValueParameterComparer))]
    [InlineData(nameof(Sample.MarkedType), typeof(ByIdParameterComparer<long>))]
    [InlineData(nameof(Sample.Plain), null)]
    public void GetComparerTypeShouldFollowLookupOrder(string propertyName, Type? expected)
    {
        // arrange
        var property = typeof(Sample).GetProperty(propertyName)!;

        // act
        var comparerType = new ParameterComparerProvider().GetComparerType(property);

        // assert
        comparerType.Should().Be(expected);
    }

    [Fact]
    public void GetComparerTypeShouldFallBackToDeclaringTypeAttribute()
    {
        // arrange
        var property = typeof(MarkedDeclaringType).GetProperty(nameof(MarkedDeclaringType.Value))!;

        // act
        var comparerType = new ParameterComparerProvider().GetComparerType(property);

        // assert
        comparerType.Should().Be(typeof(ByNoneParameterComparer));
    }

    [Fact]
    public void GetComparerTypeShouldHonorEnumOption()
    {
        // arrange
        var provider = new ParameterComparerProvider { UseByValueParameterComparerForEnumProperties = false };
        var property = typeof(Sample).GetProperty(nameof(Sample.Enum))!;

        // act
        var comparerType = provider.GetComparerType(property);

        // assert
        comparerType.Should().BeNull();
    }

    [Fact]
    public void GetShouldReturnCachedComparerInstances()
    {
        // act
        var defaultComparer = ParameterComparerProvider.Get((Type?)null);
        var byValue1 = ParameterComparerProvider.Get(typeof(ByValueParameterComparer));
        var byValue2 = ParameterComparerProvider.Get(typeof(ByValueParameterComparer));
        var forProperty = new ParameterComparerProvider().Get(typeof(Sample).GetProperty(nameof(Sample.Plain))!);

        // assert
        defaultComparer.Should().BeSameAs(DefaultParameterComparer.Instance);
        byValue1.Should().BeOfType<ByValueParameterComparer>();
        byValue2.Should().BeSameAs(byValue1);
        forProperty.Should().BeSameAs(DefaultParameterComparer.Instance);
    }

    [Fact]
    public void GetShouldRejectNonComparerTypes()
    {
        // act
        var get = () => ParameterComparerProvider.Get(typeof(string));

        // assert
        get.Should().Throw<ArgumentException>();
    }

    // Nested types

    public enum SampleEnum { A, B }

    [ParameterComparer(typeof(ByIdParameterComparer<long>))]
    public sealed class MarkedValue;

    public sealed class Sample
    {
        [ParameterComparer(typeof(ByRefParameterComparer))]
        public SampleEnum Explicit { get; set; }
        public SampleEnum Enum { get; set; }
        public Symbol Symbol { get; set; }
        public Moment Moment { get; set; }
        public MarkedValue? MarkedType { get; set; }
        public string? Plain { get; set; }
    }

    [ParameterComparer(typeof(ByNoneParameterComparer))]
    public sealed class MarkedDeclaringType
    {
        public string? Value { get; set; }
    }
}
