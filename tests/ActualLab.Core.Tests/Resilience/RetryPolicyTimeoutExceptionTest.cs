using ActualLab.Resilience;

namespace ActualLab.Tests.Resilience;

public class RetryPolicyTimeoutExceptionTest
{
    [Fact]
    public void ConstructorsShouldUseDefaultMessageAndKeepInnerException()
    {
        // arrange
        var inner = new TransientException();

        // act
        var errors = new[] {
            new RetryPolicyTimeoutException(),
            new RetryPolicyTimeoutException((string?)null),
            new RetryPolicyTimeoutException(inner),
            new RetryPolicyTimeoutException("custom", inner),
        };

        // assert
        errors.Should().AllBeAssignableTo<TimeoutException>();
        errors.Take(3).Select(e => e.Message).Should().AllBe("Retry policy timeout.");
        errors[2].InnerException.Should().BeSameAs(inner);
        errors[3].Message.Should().Be("custom");
    }

    [Fact]
    public async Task RetryPolicyShouldThrowItWhenTryTimesOut()
    {
        // arrange
        var policy = new RetryPolicy(1, TimeSpan.Zero, RetryDelaySeq.Zero);

        // act
        var error = await Record.ExceptionAsync(
            () => policy.Apply<int>(async ct => {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return 0;
            }));

        // assert
        error.Should().BeOfType<RetryPolicyTimeoutException>();
    }
}
