namespace ActualLab.Fusion.Tests;

public class ConsistencyStateExtTest
{
    [Theory]
    [InlineData(ConsistencyState.Computing, true, false, false, true)]
    [InlineData(ConsistencyState.Consistent, false, true, false, true)]
    [InlineData(ConsistencyState.Invalidated, false, false, true, false)]
    public void PredicatesShouldMatchState(
        ConsistencyState state,
        bool isComputing, bool isConsistent, bool isInvalidated, bool isConsistentOrComputing)
    {
        // act
        var results = new[] {
            state.IsComputing(), state.IsConsistent(), state.IsInvalidated(), state.IsConsistentOrComputing(),
        };

        // assert
        results.Should().Equal(isComputing, isConsistent, isInvalidated, isConsistentOrComputing);
    }

    [Fact]
    public void AssertMethodsShouldThrowOnlyOnMismatch()
    {
        // act
        ConsistencyState.Consistent.AssertIs(ConsistencyState.Consistent);
        ConsistencyState.Consistent.AssertIsNot(ConsistencyState.Invalidated);
        var isError = Assert.Throws<InvalidOperationException>(
            () => ConsistencyState.Computing.AssertIs(ConsistencyState.Consistent));
        var isNotError = Assert.Throws<InvalidOperationException>(
            () => ConsistencyState.Invalidated.AssertIsNot(ConsistencyState.Invalidated));

        // assert
        isError.Message.Should().Contain("expected Consistent, was Computing");
        isNotError.Message.Should().Contain("Invalidated");
    }
}
