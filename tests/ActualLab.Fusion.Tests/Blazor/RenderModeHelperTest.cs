using ActualLab.Fusion.Blazor;
using Microsoft.AspNetCore.Components;

namespace ActualLab.Fusion.Tests.Blazor;

public class RenderModeHelperTest
{
    [Theory]
    [InlineData("s", "/a b", "fusion/renderMode/s?redirectTo=%2fa+b")]
    [InlineData("w", null, "fusion/renderMode/w?redirectTo=%7e%2f")]
    [InlineData("a b", null, "fusion/renderMode/a%20b?redirectTo=%7e%2f")]
    public void GetModeChangeUrlShouldEncodeArguments(string key, string? redirectTo, string expected)
    {
        // arrange
        using var services = NewServices();
        var helper = services.GetRequiredService<RenderModeHelper>();

        // act
        var url = helper.GetModeChangeUrl(key, redirectTo);

        // assert
        url.Should().Be(expected);
    }

    [Fact]
    public void GetCurrentModeTitleShouldReflectCircuitHubState()
    {
        // arrange
        using var services = NewServices();
        var helper = services.GetRequiredService<RenderModeHelper>();
        var titleBefore = helper.GetCurrentModeTitle();

        // act
        services.GetRequiredService<CircuitHub>().Initialize(Dispatcher.CreateDefault(), RenderModeDef.ByKey["s"]);
        var titleAfter = helper.GetCurrentModeTitle();

        // assert
        titleBefore.Should().Be("Loading...");
        helper.CurrentMode.Should().BeSameAs(RenderModeDef.ByKey["s"]);
        titleAfter.Should().Be("Server");
    }

#if NET8_0_OR_GREATER
    [Fact]
    public void GetCurrentModeTitleShouldShowActualModeForAuto()
    {
        // arrange
        using var services = NewServices();
        var helper = services.GetRequiredService<RenderModeHelper>();
        services.GetRequiredService<CircuitHub>().Initialize(Dispatcher.CreateDefault(), RenderModeDef.ByKey["a"]);

        // act
        var title = helper.GetCurrentModeTitle();

        // assert
        title.Should().Be("Auto (Server)");
    }
#endif

    [Fact]
    public void ChangeModeShouldNavigateOnlyWhenModeDiffers()
    {
        // arrange
        using var services = NewServices();
        var helper = services.GetRequiredService<RenderModeHelper>();
        var nav = (TestNavigationManager)services.GetRequiredService<NavigationManager>();
        services.GetRequiredService<CircuitHub>().Initialize(Dispatcher.CreateDefault(), RenderModeDef.ByKey["s"]);

        // act
        helper.ChangeMode(RenderModeDef.ByKey["s"]);
        var uriAfterSameMode = nav.LastUri;
        helper.ChangeMode(RenderModeDef.ByKey["w"]);

        // assert
        uriAfterSameMode.Should().BeNull();
        nav.LastUri.Should().Be(helper.GetModeChangeUrl("w", "~/page?x=1"));
        nav.LastForceLoad.Should().BeTrue();
    }

    private static ServiceProvider NewServices()
    {
        var services = new ServiceCollection();
        services.AddFusion().AddBlazor();
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        return services.BuildServiceProvider();
    }

    // Nested types

    private sealed class TestNavigationManager : NavigationManager
    {
        public string? LastUri { get; private set; }
        public bool LastForceLoad { get; private set; }

        public TestNavigationManager()
            => Initialize("https://example.com/", "https://example.com/page?x=1");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
            LastUri = uri;
            LastForceLoad = forceLoad;
        }
    }
}
