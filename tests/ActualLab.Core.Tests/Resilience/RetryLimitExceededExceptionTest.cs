using ActualLab.Resilience;

namespace ActualLab.Tests.Resilience;

public class RetryLimitExceededExceptionTest
{
    [Fact]
    public void ConstructorsShouldUseDefaultMessageAndKeepInnerException()
    {
        // arrange
        var inner = new TransientException();

        // act
        var errors = new[] {
            new RetryLimitExceededException(),
            new RetryLimitExceededException((string?)null),
            new RetryLimitExceededException(inner),
            new RetryLimitExceededException("custom", inner),
        };

        // assert
        errors.Take(3).Select(e => e.Message).Should().AllBe("Retry limit exceeded.");
        errors[2].InnerException.Should().BeSameAs(inner);
        errors[3].Message.Should().Be("custom");
        errors[3].InnerException.Should().BeSameAs(inner);
    }
}
