using ActualLab.Reflection;

namespace ActualLab.Tests.Reflection;

public class MemberwiseCopierTest
{
    public class Example
    {
        public int Property { get; set; }
        public string Field = "";
    }

    [Fact]
    public void Test()
    {
        // arrange
        var e = new Example() { Property = 3, Field = "3" };
        var c = new Example();

        // act
        MemberwiseCopier.Invoke(e, c, copier => copier.WithFields());

        // assert
        c.Property.Should().Be(e.Property);
        c.Field.Should().Be(e.Field);
    }
}
