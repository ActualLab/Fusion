using ActualLab.Reflection;

namespace ActualLab.Tests.Reflection;

public class MemberwiseClonerTest
{
    [Fact]
    public void Test()
    {
        // act + assert: value type
        var i = 3;
        MemberwiseCloner.Invoke(i).Should().Be(i);

        // arrange
        var a = new [] {1, 2, 3};

        // act
        var b = MemberwiseCloner.Invoke(a);

        // assert
        b.Should().NotBeSameAs(a);
        b.Should().Equal(a);
    }
}
