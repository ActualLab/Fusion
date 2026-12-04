namespace ActualLab.Fusion.Tests;

public class StateOptionsTest
{
    [Fact]
    public void DefaultOptionsShouldUseDefaultResultAndMutableStateComputedOptions()
    {
        // act
        var options = new MutableState<int>.Options();
        IStateOptions untypedOptions = options;

        // assert
        options.InitialValue.Should().Be(0);
        options.InitialOutput.HasError.Should().BeFalse();
        options.ComputedOptions.Should().BeSameAs(ComputedOptions.MutableStateDefault);
        options.Category.Should().BeNull();
        options.EventConfigurator.Should().BeNull();
        untypedOptions.InitialValue.Should().Be(0);
    }

    [Fact]
    public void InitialValueAndOutputShouldStayInSync()
    {
        var error = new InvalidOperationException("Initial error.");

        // act
        var byValue = new ComputedState<string>.Options() { InitialValue = "a" };
        var byOutput = new ComputedState<string>.Options() { InitialOutput = Result.NewError<string>(error) };
        StateOptions untypedOptions = new MutableState<string>.Options();
        var byUntypedValue = untypedOptions with { InitialValue = "b" };

        // assert
        byValue.InitialOutput.Value.Should().Be("a");
        ((IStateOptions)byValue).InitialOutput.Value.Should().Be("a");
        byOutput.InitialOutput.Error.Should().BeSameAs(error);
        ((IStateOptions)byOutput).InitialOutput.Error.Should().BeSameAs(error);
        byUntypedValue.InitialValue.Should().Be("b");
        byUntypedValue.InitialOutput.Value.Should().Be("b");
        ((MutableState<string>.Options)byUntypedValue).InitialValue.Should().Be("b");
    }
}
