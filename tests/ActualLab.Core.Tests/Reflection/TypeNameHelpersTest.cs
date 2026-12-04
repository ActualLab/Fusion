using ActualLab.Reflection;

namespace ActualLab.Tests.Reflection;

public class TypeNameHelpersTest
{
    [Fact]
    public void GetAssemblyQualifiedNameShouldOptionallyRemoveAssemblyDetails()
    {
        // arrange
        var type = typeof(Dictionary<int, List<string>>);

        // act
        var fullName = type.GetAssemblyQualifiedName();
        var shortName = type.GetAssemblyQualifiedName(fullName: false);

        // assert
        fullName.Should().Be(type.AssemblyQualifiedName);
        shortName.Should().NotContain("Version=").And.NotContain("PublicKeyToken=");
        shortName.Should().StartWith(type.FullName!.Substring(0, type.FullName.IndexOf('[')));
        Type.GetType(shortName).Should().Be(type);
    }

    [Theory]
    [InlineData("A.B, Asm", "A.B", "Asm")]
    [InlineData(" A.B , Asm, Version=1.0.0.0 ", "A.B", "Asm, Version=1.0.0.0")]
    [InlineData("A.B`1[[C.D, Asm2]], Asm", "A.B`1[[C.D, Asm2]]", "Asm")]
    [InlineData("A.B`1[[C.D, Asm2]]", "A.B`1[[C.D, Asm2]]", null)]
    [InlineData("A.B", "A.B", null)]
    public void SplitAssemblyQualifiedNameShouldSplitAtTopLevelComma(
        string name, string expectedTypeName, string? expectedAssemblyName)
    {
        // act
        TypeNameHelpers.SplitAssemblyQualifiedName(name, out var assemblyName, out var typeName);

        // assert
        typeName.Should().Be(expectedTypeName);
        assemblyName.Should().Be(expectedAssemblyName);
    }
}
