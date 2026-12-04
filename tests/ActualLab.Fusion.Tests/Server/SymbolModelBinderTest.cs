#if !NETFRAMEWORK
using ActualLab.Fusion.Server.Internal;

namespace ActualLab.Fusion.Tests.Server;

public class SymbolModelBinderTest
{
    [Fact]
    public async Task BindModelAsyncShouldBindQueryValue()
    {
        // act
        var result = await new SymbolModelBinder().Bind<Symbol>("name", "?name=abc");

        // assert
        result.IsModelSet.Should().BeTrue();
        result.Model.Should().Be(new Symbol("abc"));
    }

    [Fact]
    public async Task BindModelAsyncShouldFailOnMissingValue()
    {
        // act
        var result = await new SymbolModelBinder().Bind<Symbol>("name", "");

        // assert
        result.IsModelSet.Should().BeFalse();
    }

    [Fact]
    public async Task BindModelAsyncShouldRejectNullContext()
    {
        // act
        var bind = () => new SymbolModelBinder().BindModelAsync(null!);

        // assert
        await bind.Should().ThrowAsync<ArgumentNullException>();
    }
}
#endif
