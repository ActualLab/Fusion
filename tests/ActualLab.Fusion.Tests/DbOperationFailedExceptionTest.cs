using ActualLab.Fusion.EntityFramework.Operations;

namespace ActualLab.Fusion.Tests;

public class DbOperationFailedExceptionTest
{
    [Fact]
    public void ConstructorsShouldSetMessageAndInnerException()
    {
        // arrange
        var inner = new InvalidOperationException("inner");

        // act
        var empty = new DbOperationFailedException();
        var withMessage = new DbOperationFailedException("failed");
        var withInner = new DbOperationFailedException("failed", inner);

        // assert
        empty.InnerException.Should().BeNull();
        withMessage.Message.Should().Be("failed");
        withInner.Message.Should().Be("failed");
        withInner.InnerException.Should().BeSameAs(inner);
    }
}
