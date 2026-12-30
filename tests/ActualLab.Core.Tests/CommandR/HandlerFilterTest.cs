using ActualLab.Tests.CommandR.Services;

namespace ActualLab.Tests.CommandR;

public class HandlerFilterTest : CommanderTestBase
{
    public HandlerFilterTest(ITestOutputHelper @out) : base(@out)
    {
        CommandHandlerFilter = (_, commandType) =>
            !typeof(LogCommand).IsAssignableFrom(commandType)
            && !typeof(LogEvent).IsAssignableFrom(commandType);
    }

    [Fact]
    public async Task LogCommandTest()
    {
        // arrange
        var services = CreateServices();
        var command = new LogCommand() { Message = "Hi!" };

        // act + assert: any command should have at least one final handler
        await Assert.ThrowsAsync<InvalidOperationException>(async () => {
            await services.Commander().Call(command);
        });
    }

    [Fact]
    public async Task LogEventTest()
    {
        // arrange
        var services = CreateServices();
        var command = new LogEvent() { Message = "Hi!" };

        // act + assert: events may have no handlers, so this doesn't throw
        await services.Commander().Call(command);
    }
}
