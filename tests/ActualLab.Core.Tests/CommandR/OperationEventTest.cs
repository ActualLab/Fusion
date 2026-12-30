using ActualLab.CommandR.Operations;
using ActualLab.Versioning;

namespace ActualLab.Tests.CommandR;

public class OperationEventTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly Moment LoggedAt = new(DateTime.Parse("2026-10-03T12:00:00Z").ToUniversalTime());

    [Fact]
    public void ConstructorShouldTakeUuidFromValueWhenItHasOne()
    {
        // act
        var fromHasUuid = new OperationEvent(new UuidValue("value-uuid"));
        var fromEmptyUuid = new OperationEvent(new UuidValue(""));
        var fromPlainValue = new OperationEvent("plain");

        // assert
        fromHasUuid.Uuid.Should().Be("value-uuid");
        ((IHasId<string>)fromHasUuid).Id.Should().Be("value-uuid");
        fromEmptyUuid.Uuid.Should().NotBeNullOrEmpty();
        fromPlainValue.Uuid.Should().NotBeNullOrEmpty().And.NotBe(fromEmptyUuid.Uuid);
        fromPlainValue.UuidConflictStrategy.Should().Be(KeyConflictStrategy.Fail);
    }

    [Fact]
    public void SetHelpersShouldUpdatePropertiesAndReturnSameInstance()
    {
        // arrange
        var e = new OperationEvent("uuid-1", "value-1");

        // act
        var result = e
            .SetUuid("uuid-2")
            .SetValue("value-2")
            .SetLoggedAt(LoggedAt)
            .SetUuidConflictStrategy(KeyConflictStrategy.Update);

        // assert
        result.Should().BeSameAs(e);
        e.Uuid.Should().Be("uuid-2");
        e.Value.Should().Be("value-2");
        e.LoggedAt.Should().Be(LoggedAt);
        e.UuidConflictStrategy.Should().Be(KeyConflictStrategy.Update);
    }

    [Fact]
    public void SetGeneratedUuidShouldReplaceUuid()
    {
        // arrange
        var e = new OperationEvent("uuid-1", null);

        // act
        var result = e.SetGeneratedUuid();

        // assert
        result.Should().BeSameAs(e);
        e.Uuid.Should().NotBeNullOrEmpty().And.NotBe("uuid-1");
    }

    [Fact]
    public void DelayUntilShouldNeverPrecedeLoggedAt()
    {
        // arrange
        var e = new OperationEvent("uuid", null).SetLoggedAt(LoggedAt);

        // act
        var delayUntilBefore = e.SetDelayUntil(LoggedAt - TimeSpan.FromMinutes(5)).DelayUntil;
        var delayUntilAfter = e.SetDelayBy(TimeSpan.FromMinutes(5)).DelayUntil;

        // assert
        delayUntilBefore.Should().Be(LoggedAt);
        delayUntilAfter.Should().Be(LoggedAt + TimeSpan.FromMinutes(5));
        e.Uuid.Should().Be("uuid", because: "an unquantized delay doesn't make the Uuid a dedup key");
        e.UuidConflictStrategy.Should().Be(KeyConflictStrategy.Fail);
    }

    [Fact]
    public void SetDelayByWithOffsetShouldQuantizeAndMakeUuidDedupKey()
    {
        // arrange
        var e = NewEvent();

        // act
        var result = e.SetDelayBy(
            TimeSpan.FromMinutes(3), TimeSpan.FromHours(1), TimeSpan.FromMinutes(10), "prefix");

        // assert
        result.Should().BeSameAs(e);
        e.DelayUntil.Should().Be(LoggedAt + TimeSpan.FromMinutes(10));
        e.Uuid.Should().Be($"prefix-at-{e.DelayUntil.EpochOffsetTicks:x}");
        e.UuidConflictStrategy.Should().Be(KeyConflictStrategy.Skip);
    }

    [Fact]
    public void QuantizedDelayShouldUseUuidAsDefaultPrefix()
    {
        // act
        var e = NewEvent().SetDelayBy(TimeSpan.FromMinutes(3), TimeSpan.FromHours(1), TimeSpan.Zero);

        // assert
        e.Uuid.Should().Be($"uuid-at-{e.DelayUntil.EpochOffsetTicks:x}");
    }

    [Fact]
    public void SetDelayByShouldRequireLoggedAt()
    {
        // arrange
        var e = new OperationEvent("uuid", null);
        var delay = TimeSpan.FromMinutes(5);

        // act
        var actions = new Action[] {
            () => e.SetDelayBy(delay),
            () => e.SetDelayBy(delay, TimeSpan.FromHours(1)),
            () => e.SetDelayBy(delay, TimeSpan.FromHours(1), TimeSpan.Zero),
        };

        // assert
        foreach (var action in actions)
            action.Should().Throw<InvalidOperationException>().WithMessage("*AddEvent*");
        e.DelayUntil.Should().Be(default(Moment));
    }

    // Private methods

    private static OperationEvent NewEvent()
        => new OperationEvent("uuid", null).SetLoggedAt(LoggedAt);

    // Nested types

    private sealed record UuidValue(string Uuid) : IHasUuid;
}
