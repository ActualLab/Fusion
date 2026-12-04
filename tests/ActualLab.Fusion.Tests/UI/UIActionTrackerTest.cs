using ActualLab.Fusion.UI;
using ActualLab.Time.Testing;

namespace ActualLab.Fusion.Tests.UI;

public class UIActionTrackerTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task InstantUpdatesShouldBeEnabledWhileActionRunsAndShortlyAfter()
    {
        // arrange
        await using var services = CreateServices();
        using var clock = new TestClock();
        await using var uiActionTracker = new UIActionTracker(
            new() { Clock = clock, InstantUpdatePeriod = TimeSpan.FromMinutes(1) }, services);
        var resultSource = TaskCompletionSourceExt.New<int>();
        var action = new UIAction<int>(new UIDivideCommand(2, 1), clock, resultSource.Task, default);
        var isEnabledInitially = uiActionTracker.AreInstantUpdatesEnabled();
        var whenEnabled = uiActionTracker.WhenInstantUpdatesEnabled();

        // act
        uiActionTracker.Register(action);
        var runningActionCount = uiActionTracker.RunningActionCount;
        var isEnabledWhileRunning = uiActionTracker.AreInstantUpdatesEnabled();
        resultSource.SetResult(2);
        await action.WhenCompleted();
        var isEnabledRightAfterCompletion = uiActionTracker.AreInstantUpdatesEnabled();
        clock.Settings = new TestClockSettings(TimeSpan.FromMinutes(2));
        var isEnabledAfterInstantUpdatePeriod = uiActionTracker.AreInstantUpdatesEnabled();

        // assert
        isEnabledInitially.Should().BeFalse();
        whenEnabled.IsCompleted.Should().BeTrue();
        runningActionCount.Should().Be(1);
        isEnabledWhileRunning.Should().BeTrue();
        isEnabledRightAfterCompletion.Should().BeTrue();
        isEnabledAfterInstantUpdatePeriod.Should().BeFalse();
        uiActionTracker.RunningActionCount.Should().Be(0);
        uiActionTracker.LastAction.Value.Should().BeSameAs(action);
        uiActionTracker.LastResult.Value.Should().BeSameAs(action.Result);
        uiActionTracker.Clock.Should().BeSameAs(clock);
    }

    [Fact]
    public async Task DisposedTrackerShouldIgnoreNewActions()
    {
        // arrange
        await using var services = CreateServices();
        var uiActionTracker = new UIActionTracker(new(), services);
        var action = new UIAction<int>(new UIDivideCommand(1, 1), uiActionTracker.Clock, Task.FromResult(1), default);

        // act
        await uiActionTracker.DisposeAsync();
        uiActionTracker.Register(action);

        // assert
        uiActionTracker.RunningActionCount.Should().Be(0);
        uiActionTracker.LastAction.Value.Should().BeNull();
        uiActionTracker.LastResult.Value.Should().BeNull();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => uiActionTracker.LastAction.WhenNext());
    }
}
