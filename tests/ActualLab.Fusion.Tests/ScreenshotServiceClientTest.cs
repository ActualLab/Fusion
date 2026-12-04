using ActualLab.Fusion.Tests.Services;
using ActualLab.OS;

namespace ActualLab.Fusion.Tests;

public class ScreenshotServiceClientTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        if (!isClient)
            fusion.AddService<IScreenshotService, ScreenshotService>();
        else
            fusion.AddClient<IScreenshotService>();
    }

    [Fact]
    [Slow]
    public async Task BasicTest()
    {
        // arrange
        if (OSInfo.IsAnyUnix)
            // Screenshots don't work on Unix
            return;

        var epsilon = TimeSpan.FromSeconds(1);

        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        await Delay(0.25);
        var service = (ScreenshotService)Services.GetRequiredService<IScreenshotService>();
        var clientService = ClientServices.GetRequiredService<IScreenshotService>();

        // act + assert
        var initialScreenshotCount = service.ScreenshotCount;
        for (var i = 0; i < 50; i++) {
            var startedAt = Moment.Now;
            var c = await Computed.Capture(() => clientService.GetScreenshot(100));
            var screenshot = c.Value;
            screenshot.Should().NotBeNull();
            var endedAt = Moment.Now;

            var callDuration = endedAt - startedAt;
            var delay = endedAt - screenshot.CapturedAt;
            Log?.LogInformation("Call duration: {Duration}, delay: {Delay}", callDuration, delay);

            delay.Should().BeLessThan(epsilon);
            await Task.Delay(TimeSpan.FromSeconds(0.05));
        }
        var screenshotCount = service.ScreenshotCount - initialScreenshotCount;
        screenshotCount.Should().BeLessThan(15);
    }
}
