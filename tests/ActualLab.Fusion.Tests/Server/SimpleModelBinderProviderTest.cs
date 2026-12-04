#if !NETFRAMEWORK
using ActualLab.Fusion.Server.Internal;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ActualLab.Fusion.Tests.Server;

public class SimpleModelBinderProviderTest
{
    [Fact]
    public void GetBinderShouldReturnBinderOnlyForMatchingModelType()
    {
        // arrange
        var provider = new SimpleModelBinderProvider<Symbol, SymbolModelBinder>();

        // act
        var symbolBinder = provider.GetBinder(new TestProviderContext(typeof(Symbol)));
        var stringBinder = provider.GetBinder(new TestProviderContext(typeof(string)));

        // assert
        symbolBinder.Should().BeOfType<SymbolModelBinder>();
        stringBinder.Should().BeNull();
    }

    [Fact]
    public void GetBinderShouldRejectNullContext()
    {
        // arrange
        var provider = new SimpleModelBinderProvider<Moment, MomentModelBinder>();

        // act
        var getBinder = () => provider.GetBinder(null!);

        // assert
        getBinder.Should().Throw<ArgumentNullException>();
    }

    // Nested types

    private sealed class TestProviderContext(Type modelType) : ModelBinderProviderContext
    {
        private static readonly EmptyModelMetadataProvider StaticMetadataProvider = new();

        public override BindingInfo BindingInfo { get; } = new();
        public override ModelMetadata Metadata { get; } = StaticMetadataProvider.GetMetadataForType(modelType);
        public override IModelMetadataProvider MetadataProvider => StaticMetadataProvider;

        public override IModelBinder CreateBinder(ModelMetadata metadata)
            => throw new NotSupportedException();
    }
}
#endif
