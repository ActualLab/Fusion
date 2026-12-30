using ActualLab.Tests.CommandR.Services;

namespace ActualLab.Tests.CommandR;

public class BasicTest(ITestOutputHelper @out) : CommanderTestBase(@out)
{
    [Fact]
    public async Task LogCommandTest()
    {
        var services = CreateServices();
        var command = new LogCommand() { Message = "Hi!" };
        await services.Commander().Call(command);
    }

    [Fact]
    public async Task LogEventTest()
    {
        var services = CreateServices();
        var command = new LogEvent() { Message = "Hi!" };
        await services.Commander().Call(command);
    }

    [Fact]
    public async Task DivCommandTest()
    {
        // arrange
        var services = CreateServices();
        var command = new DivCommand() { Divisible = 4, Divisor = 2 };

        // act
        var result = await services.Commander().Call(command);

        // assert
        result.Should().Be(2);
    }

    [Fact]
    public async Task DivByZeroCommandTest()
    {
        // arrange
        var services = CreateServices();
        var command = new DivCommand() { Divisible = 4, Divisor = 0 };

        // act + assert
        await Assert.ThrowsAsync<DivideByZeroException>(async () => {
            await services.Commander().Call(command);
        });
    }

    [Fact]
    public async Task MultiChainCommandTest()
    {
        // arrange
        var services = CreateServices();
        var mathService = (MathService)services.GetRequiredService<IMathService>();

        // act + assert: set, then inc
        mathService.Value = 0;
        var setCompletion = TaskCompletionSourceExt.New<Unit>();
        var command = new IncSetFailCommand() {
            SetValue = 2,
            IncrementBy = 1,
            SetCompletion = setCompletion,
            WhenIncAllowed = setCompletion.Task,
        };
        await services.Commander().Call(command);
        mathService.Value.Should().Be(3);

        // act + assert: inc, then set
        mathService.Value = 0;
        var incCompletion = TaskCompletionSourceExt.New<Unit>();
        command = new IncSetFailCommand() {
            SetValue = 2,
            IncrementBy = 1,
            IncCompletion = incCompletion,
            WhenSetAllowed = incCompletion.Task,
        };
        await services.Commander().Call(command);
        mathService.Value.Should().Be(2);

        // act + assert: fail early
        var failCompletion = TaskCompletionSourceExt.New<Unit>();
        command = new IncSetFailCommand() {
            MustFail = true,
            FailCompletion = failCompletion,
            WhenSetAllowed = failCompletion.Task,
            WhenIncAllowed = failCompletion.Task,
        };
        await Assert.ThrowsAsync<InvalidOperationException>(async () => {
            await services.Commander().Call(command);
        });

        // act + assert: fail late
        setCompletion = TaskCompletionSourceExt.New<Unit>();
        incCompletion = TaskCompletionSourceExt.New<Unit>();
        command = new IncSetFailCommand() {
            MustFail = true,
            SetCompletion = setCompletion,
            IncCompletion = incCompletion,
            WhenFailAllowed = Task.WhenAll(setCompletion.Task, incCompletion.Task),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(async () => {
            await services.Commander().Call(command);
        });
    }

    [Fact]
    public async Task RecSumCommandTest()
    {
        // arrange
        var tag = new object();
        RecSumCommand.Tag.Value = tag;
        var services = CreateServices();

        // act + assert: a nested call
        CommandContext.Current.Should().BeNull();
        var result = await services.Commander().Call(new RecSumCommand() {
            Arguments = [1, 2, 3]
        });
        result.Should().Be(6);

        // act + assert: an outermost call
        CommandContext.Current.Should().BeNull();
        result = await services.Commander().Call(new RecSumCommand() {
            Arguments = [1, 2, 3, 4],
        }, isOutermost: true);
        result.Should().Be(10);

        // assert: the context is gone, the tag is intact
        CommandContext.Current.Should().BeNull();
        RecSumCommand.Tag.Value.Should().Be(tag);
    }
}
