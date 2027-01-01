using ActualLab.Testing;
using Xunit.Sdk;

namespace ActualLab.Tests.Testing;

public class TestExtTest
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(1);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenShouldCheckChainedAssertionsEveryTime(bool useAsyncCondition)
    {
        // arrange
        var items = new List<int>();
        var checkCount = 0;

        // act
        await When(Check, useAsyncCondition, TestTimeout);

        // assert
        checkCount.Should().Be(5);
        return;

        void Check()
        {
            if (++checkCount == 5)
                items.Add(1);
            items.Should().Contain(x => x == 1); // Such assertions support .Which
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenShouldFailIfChainedAssertionNeverSucceeds(bool useAsyncCondition)
    {
        // act
        var wait = () => When(
            () => Array.Empty<int>().Should().Contain(x => x == 1),
            useAsyncCondition, TimeSpan.FromSeconds(0.1));

        // assert
        await wait.Should().ThrowAsync<XunitException>();
    }

    // Private methods

    private static Task When(Action condition, bool useAsyncCondition, TimeSpan waitDuration)
    {
        var checkIntervals = Intervals.Fixed(CheckInterval);
        return useAsyncCondition
            ? TestExt.When(
                () => {
                    condition.Invoke();
                    return Task.CompletedTask;
                }, checkIntervals, waitDuration)
            : TestExt.When(condition, checkIntervals, waitDuration);
    }
}
