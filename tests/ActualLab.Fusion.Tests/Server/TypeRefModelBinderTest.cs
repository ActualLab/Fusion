#if !NETFRAMEWORK
using ActualLab.Fusion.Server.Internal;
using ActualLab.Reflection;

namespace ActualLab.Fusion.Tests.Server;

public class TypeRefModelBinderTest
{
    [Fact]
    public async Task BindModelAsyncShouldBindResolvableTypeRef()
    {
        // arrange
        var typeName = typeof(Moment).AssemblyQualifiedName!;
        var query = "?type=" + Uri.EscapeDataString(typeName);

        // act
        var result = await new TypeRefModelBinder().Bind<TypeRef>("type", query);

        // assert
        result.IsModelSet.Should().BeTrue();
        var typeRef = result.Model.Should().BeOfType<TypeRef>().Subject;
        typeRef.AssemblyQualifiedName.Should().Be(typeName);
        typeRef.Resolve().Should().Be(typeof(Moment));
    }

    [Fact]
    public async Task BindModelAsyncShouldFailOnMissingValue()
    {
        // act
        var result = await new TypeRefModelBinder().Bind<TypeRef>("type", "");

        // assert
        result.IsModelSet.Should().BeFalse();
    }

    [Fact]
    public async Task BindModelAsyncShouldRejectNullContext()
    {
        // act
        var bind = () => new TypeRefModelBinder().BindModelAsync(null!);

        // assert
        await bind.Should().ThrowAsync<ArgumentNullException>();
    }
}
#endif
