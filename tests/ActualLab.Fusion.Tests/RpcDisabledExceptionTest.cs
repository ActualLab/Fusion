namespace ActualLab.Fusion.Tests;

public class RpcDisabledExceptionTest
{
    [Fact]
    public void ConstructorsShouldFallBackToDefaultMessage()
    {
        var innerException = new TimeoutException();

        // act
        var byDefault = new RpcDisabledException();
        var byNullMessage = new RpcDisabledException(null);
        var byMessage = new RpcDisabledException("Custom.", innerException);
        var byNullMessageAndInner = new RpcDisabledException(null, innerException);

        // assert
        byDefault.Should().BeAssignableTo<InvalidOperationException>();
        byDefault.Message.Should().Contain("Invalidation.Begin()");
        byNullMessage.Message.Should().Be(byDefault.Message);
        byMessage.Message.Should().Be("Custom.");
        byMessage.InnerException.Should().BeSameAs(innerException);
        byNullMessageAndInner.Message.Should().Be(byDefault.Message);
        byNullMessageAndInner.InnerException.Should().BeSameAs(innerException);
    }
}
