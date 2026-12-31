using ActualLab.Fusion.UI;
using ActualLab.Internal;
using ActualLab.Reflection;

namespace ActualLab.Fusion.Tests;

public class ResultContractTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task ImplementationsShouldBeConsistentOnValue()
    {
        // arrange
        await using var services = CreateServices();
        var results = await GetResults(services, 1);

        // act + assert
        foreach (var result in results) {
            WriteLine($"{result.GetType().GetName()}");
            var (untypedValue, untypedError) = result;
            result.HasValue.Should().BeTrue();
            result.HasError.Should().BeFalse();
            result.Error.Should().BeNull();
            result.Value.Should().Be(1);
            result.ValueOrNull.Should().Be(1);
            untypedValue.Should().Be(1);
            untypedError.Should().BeNull();
            result.GetUntypedValueOrErrorBox().Should().Be(1);
            result.ToTypedResult<int>().Should().Be(new Result<int>(1));
            if (result is not IResult<int> typedResult)
                continue;

            typedResult.Deconstruct(out int value, out var error);
            typedResult.Value.Should().Be(1);
            typedResult.ValueOrDefault.Should().Be(1);
            value.Should().Be(1);
            error.Should().BeNull();
        }
    }

    [Fact]
    public async Task ImplementationsShouldBeConsistentOnError()
    {
        // arrange
        await using var services = CreateServices();
        var expectedError = new InvalidOperationException("Test");
        var results = await GetResults(services, Result.NewError<int>(expectedError));

        // act + assert
        foreach (var result in results) {
            WriteLine($"{result.GetType().GetName()}");
            var (untypedValue, untypedError) = result;
            result.HasValue.Should().BeFalse();
            result.HasError.Should().BeTrue();
            result.Error.Should().BeSameAs(expectedError);
            Assert.Throws<InvalidOperationException>(() => result.Value).Should().BeSameAs(expectedError);
            result.ValueOrNull.Should().BeNull();
            untypedValue.Should().BeNull();
            untypedError.Should().BeSameAs(expectedError);
            result.GetUntypedValueOrErrorBox().Should().BeOfType<ErrorBox>()
                .Which.Error.Should().BeSameAs(expectedError);
            result.IsValueUntyped(out _).Should().BeFalse();
            result.ToTypedResult<int>().Error.Should().BeSameAs(expectedError);
            if (result is not IResult<int> typedResult)
                continue;

            typedResult.Deconstruct(out int value, out var error);
            Assert.Throws<InvalidOperationException>(() => typedResult.Value).Should().BeSameAs(expectedError);
            typedResult.ValueOrDefault.Should().Be(0);
            value.Should().Be(0);
            error.Should().BeSameAs(expectedError);
        }
    }

    // Private methods

    private static async Task<IResult[]> GetResults(IServiceProvider services, Result<int> result)
    {
        var stateFactory = services.StateFactory();
        var mutableState = stateFactory.NewMutable(result);
        using var computedState = stateFactory.NewComputed<int>(FixedDelayer.NextTick, _ => result.ToTask());
        await computedState.Computed.Update();
        var action = new UIAction<int>(LocalCommand.New(() => 1), CpuClock.Instance, result.ToTask(), default);
        return [
            result,
            result.ToUntypedResult(),
            mutableState,
            mutableState.Computed,
            computedState,
            computedState.Computed,
            new UIActionResult<int>(action, result, action.StartedAt),
        ];
    }
}
