using ActualLab.Fusion.UI;

namespace ActualLab.Fusion.Tests.UI;

public class UIActionFailureTrackerTest(ITestOutputHelper @out) : UITestBase(@out)
{
    private static readonly TimeSpan WaitDuration = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task FailureTrackerShouldCollectDistinctFailures()
    {
        // arrange
        await using var services = CreateServices(s => s.AddScoped(_ => new UIActionFailureTracker.Options() {
            MaxDuplicateRecency = TimeSpan.FromHours(1),
        }));
        using var scope = services.CreateScope();
        var uiCommander = scope.ServiceProvider.UICommander();
        var failureTracker = scope.ServiceProvider.GetRequiredService<UIActionFailureTracker>();

        // act
        var failure1 = await uiCommander.Run(new UIDivideCommand(1, 0));
        await uiCommander.Run(new UIDivideCommand(1, 0));
        await uiCommander.Run(new UIDivideCommand(4, 2));
        var failure2 = await uiCommander.Run(new UIDivideCommand(2, 0));
        await TestExt.When(() => failureTracker.Count.Should().Be(2), WaitDuration);

        // assert
        failureTracker.Items.Should().Equal(failure1, failure2);
        failureTracker.WhenRunning.Should().NotBeNull();
        failureTracker.ToString().Should().Contain("2 item(s)");
    }

    [Fact]
    public async Task FailureTrackerShouldKeepDuplicatesWhenRecencyIsZero()
    {
        // arrange
        await using var services = CreateServices(s => s.AddScoped(_ => new UIActionFailureTracker.Options() {
            MaxDuplicateRecency = TimeSpan.Zero,
        }));
        using var scope = services.CreateScope();
        var uiCommander = scope.ServiceProvider.UICommander();
        var failureTracker = scope.ServiceProvider.GetRequiredService<UIActionFailureTracker>();

        // act
        await uiCommander.Run(new UIDivideCommand(1, 0));
        await uiCommander.Run(new UIDivideCommand(1, 0));
        await TestExt.When(() => failureTracker.Count.Should().Be(2), WaitDuration);
        failureTracker.Clear();

        // assert
        failureTracker.Count.Should().Be(0);
    }
}
