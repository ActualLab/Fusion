namespace ActualLab.Tests.CommandR;

public class CommandHandlerTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void EqualityShouldBeReferenceBased()
    {
        // arrange
        var handler = new TestHandler("handler");
        var twin = new TestHandler("handler");
        var copy = handler with { };

        // act
        var equalsSelf = handler.Equals(handler);
        var equalsTwin = handler.Equals(twin);
        var equalsCopy = handler.Equals(copy);
        var equalsTwinAsBase = ((CommandHandler)handler).Equals((CommandHandler)twin);

        // assert
        equalsSelf.Should().BeTrue();
        equalsTwin.Should().BeFalse();
        equalsCopy.Should().BeFalse();
        equalsTwinAsBase.Should().BeFalse();
    }

    [Fact]
    public void ToStringShouldIncludePriorityAndFilterFlag()
    {
        // act
        var handlerText = new TestHandler("handler", Priority: 5).ToString();
        var filterText = new TestHandler("filter", IsFilter: true, Priority: -1).ToString();

        // assert
        handlerText.Should().Be("handler[Priority = 5]");
        filterText.Should().Be("filter[Priority = -1, IsFilter = true]");
    }

    [Fact]
    public void GenericHandlerShouldExposeCommandType()
    {
        // act
        var handler = new TestHandler("handler");

        // assert
        handler.CommandType.Should().Be(typeof(TestCommand));
        handler.IsFilter.Should().BeFalse();
        handler.Priority.Should().Be(0);
    }

    // Nested types

    public sealed record TestCommand : ICommand<int>;

    private sealed record TestHandler(string Id, bool IsFilter = false, double Priority = 0)
        : CommandHandler<TestCommand>(Id, IsFilter, Priority)
    {
        public override Type GetHandlerServiceType()
            => typeof(object);

        public override object GetHandlerService(ICommand command, CommandContext context)
            => this;

        public override Task Invoke(ICommand command, CommandContext context, CancellationToken cancellationToken)
            => Task.CompletedTask;

        // Without this, the record would synthesize its own ToString
        public override string ToString() => base.ToString();
    }
}
