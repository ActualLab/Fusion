namespace ActualLab.Tests.Async;

public class AsyncStateTest
{
    [Fact]
    public void SetNextShouldBuildLinkedList()
    {
        // arrange
        var first = new AsyncState<int>(1);

        // act
        var second = first.SetNext(2);
        var third = second.SetNext(3);
        var notSet = first.TrySetNext(99);

        // assert
        first.HasNext.Should().BeTrue();
        first.Next.Should().BeSameAs(second);
        first.Last.Should().BeSameAs(third);
        first.LastNonFinal.Should().BeSameAs(third);
        third.HasNext.Should().BeFalse();
        third.Next.Should().BeNull();
        notSet.Should().BeSameAs(first);
        third.ToString().Should().Be("AsyncState<Int32>(3)");
    }

    [Fact]
    public void InterfaceMembersShouldMatchTypedOnes()
    {
        // arrange
        var first = new AsyncState<string>("a");
        var second = first.SetNext("b");
        IAsyncState<string> typed = first;
        IAsyncState untyped = first;

        // act
        var typedNext = typed.Next;
        var untypedNext = untyped.Next;

        // assert
        typedNext.Should().BeSameAs(second);
        untypedNext.Should().BeSameAs(second);
        typed.Last.Should().BeSameAs(second);
        untyped.Last.Should().BeSameAs(second);
        typed.LastNonFinal.Should().BeSameAs(second);
        untyped.LastNonFinal.Should().BeSameAs(second);
        untyped.WhenNext().IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task WhenShouldWaitForMatchingValue()
    {
        // arrange
        var first = new AsyncState<int>(0);
        IAsyncState<int> typed = first;
        var whenTwo = first.When(x => x == 2);
        var whenTwoUntyped = typed.When(x => x == 2);

        // act
        var whenTwoIsCompletedEarly = whenTwo.IsCompleted;
        var last = first.SetNext(1).SetNext(2);

        // assert
        whenTwoIsCompletedEarly.Should().BeFalse();
        (await whenTwo).Should().BeSameAs(last);
        (await whenTwoUntyped).Should().BeSameAs(last);
    }

    [Fact]
    public async Task EnumerationShouldYieldStatesAndValuesUntilFinal()
    {
        // arrange
        var first = new AsyncState<int>(1);
        var second = first.SetNext(2);
        var third = second.SetNext(3);
        third.SetFinal(new InvalidOperationException("done"));

        // act
        var values = new List<int>();
        var valuesError = await Record.ExceptionAsync(async () => {
            await foreach (var value in first.Changes())
                values.Add(value);
        });
        var states = new List<int>();
        var statesError = await Record.ExceptionAsync(async () => {
            await foreach (var state in (IAsyncEnumerable<AsyncState<int>>)first)
                states.Add(state.Value);
        });
        var interfaceStates = new List<int>();
        var interfaceStatesError = await Record.ExceptionAsync(async () => {
            await foreach (var state in (IAsyncEnumerable<IAsyncState<int>>)first)
                interfaceStates.Add(state.Value);
        });

        // assert
        values.Should().Equal(1, 2, 3);
        states.Should().Equal(1, 2, 3);
        interfaceStates.Should().Equal(1, 2, 3);
        valuesError.Should().BeOfType<InvalidOperationException>();
        statesError.Should().BeOfType<InvalidOperationException>();
        interfaceStatesError.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public void FinalStateShouldBeReportedAndRequireNonFinalShouldThrow()
    {
        // arrange
        var first = new AsyncState<int>(1);
        var second = first.SetNext(2);
        var cancelled = new AsyncState<int>(3);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // act
        var isSet = second.TrySetFinal(new InvalidOperationException("failed"));
        var isSetAgain = second.TrySetFinal(new InvalidOperationException("ignored"));
        cancelled.SetFinal(cts.Token);
        var isCancelledAgain = cancelled.TrySetFinal(cts.Token);

        // assert
        isSet.Should().BeTrue();
        isSetAgain.Should().BeFalse();
        isCancelledAgain.Should().BeFalse();
        second.IsFinal.Should().BeTrue();
        cancelled.IsFinal.Should().BeTrue();
        first.IsFinal.Should().BeFalse();
        first.RequireNonFinal().Should().BeSameAs(first);
        first.LastNonFinal.Should().BeSameAs(second);
        Assert.Throws<InvalidOperationException>(() => second.RequireNonFinal()).Message.Should().Be("failed");
        Assert.ThrowsAny<OperationCanceledException>(() => cancelled.RequireNonFinal(() => new KeyNotFoundException()));
    }
}
