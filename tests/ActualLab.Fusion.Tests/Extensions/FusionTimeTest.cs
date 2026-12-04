using ActualLab.Fusion.Extensions;

namespace ActualLab.Fusion.Tests.Extensions;

public class FusionTimeTest : FusionTestBase
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    public FusionTimeTest(ITestOutputHelper @out) : base(@out)
        => UseTestClock = true;

    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var time = Services.GetRequiredService<IFusionTime>();

        // act + assert: Now()
        var cTime = await Computed.Capture(() => time.Now());
        cTime.IsConsistent().Should().BeTrue();
        (Moment.Now - cTime.Value).Should().BeLessThan(TimeSpan.FromSeconds(1.1));
        await Delay(1.3);
        cTime.IsConsistent().Should().BeFalse();

        // act + assert: Now(updatePeriod)
        cTime = await Computed.Capture(() => time.Now(TimeSpan.FromMilliseconds(200)));
        cTime.IsConsistent().Should().BeTrue();
        await Delay(0.25);
        cTime.IsConsistent().Should().BeFalse();

        // act + assert: GetMomentsAgo
        var now = Moment.Now;
        var ago = await time.GetMomentsAgo(now);
        ago.Should().Be("just now");
        await Delay(1.8);
        ago = await time.GetMomentsAgo(now);
        ago.Should().Be("1 second ago");
    }
}
