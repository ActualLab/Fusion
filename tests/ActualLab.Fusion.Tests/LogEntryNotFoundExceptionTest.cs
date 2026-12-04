using ActualLab.Fusion.EntityFramework.LogProcessing;

namespace ActualLab.Fusion.Tests;

public class LogEntryNotFoundExceptionTest
{
    [Fact]
    public void ConstructorsShouldUseDefaultMessageWhenNoneIsGiven()
    {
        // arrange
        var inner = new InvalidOperationException("inner");

        // act
        var empty = new LogEntryNotFoundException();
        var withNullMessage = new LogEntryNotFoundException((string?)null);
        var withMessage = new LogEntryNotFoundException("missing");
        var withInner = new LogEntryNotFoundException(inner);
        var withBoth = new LogEntryNotFoundException("missing", inner);

        // assert
        empty.Message.Should().Be("Log entry not found.");
        withNullMessage.Message.Should().Be("Log entry not found.");
        withMessage.Message.Should().Be("missing");
        withInner.Message.Should().Be("Log entry not found.");
        withInner.InnerException.Should().BeSameAs(inner);
        withBoth.Message.Should().Be("missing");
        withBoth.InnerException.Should().BeSameAs(inner);
    }
}
