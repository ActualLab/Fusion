using System.Web;
using ActualLab.OS;

namespace ActualLab.Fusion.Blazor;

/// <summary>
/// Provides helpers for querying and switching the current Blazor render mode.
/// </summary>
public class RenderModeHelper(CircuitHub circuitHub)
{
    protected CircuitHub CircuitHub { get; } = circuitHub;

    public RenderModeDef? CurrentMode => CircuitHub.WhenInitialized.IsCompleted
        ? CircuitHub.RenderMode
        : null;

    public virtual string GetCurrentModeTitle()
    {
        var currentMode = CurrentMode;
        if (currentMode is null)
            return "Loading...";

        var actualMode = string.Equals(currentMode.Key, "a", StringComparison.Ordinal)
            ? OSInfo.IsWebAssembly
                ? RenderModeDef.ByKey.GetValueOrDefault("w")
                : RenderModeDef.ByKey.GetValueOrDefault("s")
            : null;
        return actualMode is null
            ? currentMode.Title
            : $"{currentMode.Title} ({actualMode.Title})";
    }

    public virtual void ChangeMode(RenderModeDef renderMode)
    {
        if (CurrentMode == renderMode)
            return;

        var navigationManager = CircuitHub.Nav;
        // NavigationManager.Uri is absolute, and RedirectUrlHelper (IUrlHelper.IsLocalUrl)
        // rejects absolute URLs even when same-origin - silently sending you to "~/" instead.
        // "~/" + base-relative path is what it accepts, and it survives sub-path hosting.
        var redirectTo = "~/" + navigationManager.ToBaseRelativePath(navigationManager.Uri);
        var switchUrl = GetModeChangeUrl(renderMode.Key, redirectTo);
        navigationManager.NavigateTo(switchUrl, true);
    }

    // The URL is relative to the base URI, so it works with sub-path hosting
    public virtual string GetModeChangeUrl(string renderModeKey, string? redirectTo = null)
    {
        redirectTo ??= "~/";
        return $"fusion/renderMode/{Uri.EscapeDataString(renderModeKey)}"
            + $"?redirectTo={HttpUtility.UrlEncode(redirectTo)}";
    }
}
