using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Blazor;
using ActualLab.Fusion.Blazor.Authentication;
using ActualLab.Fusion.EntityFramework;
using Microsoft.AspNetCore.Components;
using User = ActualLab.Fusion.Authentication.User;

namespace ActualLab.Fusion.Tests.Blazor;

[Regression]
public class AuthStateProviderTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task CascadingAuthStateShouldReplaceItsTaskOnlyWhenAuthStateChanges()
    {
        // arrange
        var session = Session.New();
        var services = new ServiceCollection();
        var fusion = services.AddFusion();
        fusion.AddInMemoryAuthService();
        fusion.AddBlazor().AddAuthentication();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ISessionResolver>().Session = session;
        using var renderer = new TestRenderer(scope.ServiceProvider);
        AuthStateProbe? probe = null;
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal) {
            [nameof(CascadingAuthState.ChildContent)] = (RenderFragment)(builder => {
                builder.OpenComponent<AuthStateProbe>(0);
                builder.AddComponentReferenceCapture(1, x => probe = (AuthStateProbe)x);
                builder.CloseComponent();
            }),
        };
        var component = await renderer.Render<CascadingAuthState>(parameters);
        var guestTask = probe!.AuthStateTask!;

        // act + assert: no change
        await renderer.SetParameters(component, parameters);
        probe.AuthStateTask.Should().BeSameAs(guestTask);
        (await guestTask).User.Should().BeNull();

        // act + assert: sign in
        var signInCommand = new AuthBackend_SignIn(session, new User("Bob").WithIdentity("g:1"));
        await provider.Commander().Call(signInCommand);
        var authStateProvider = scope.ServiceProvider.GetRequiredService<AuthStateProvider>();
        await TestExt.When(async () => {
            var authState = (AuthState)await authStateProvider.GetAuthenticationStateAsync();
            authState.User?.Name.Should().Be("Bob");
            authState.User.Should().NotBeNull();
        }, Timeout);
        await renderer.SetParameters(component, parameters);
        var signedInTask = probe.AuthStateTask!;
        signedInTask.Should().NotBeSameAs(guestTask);
        (await signedInTask).User!.Name.Should().Be("Bob");
        renderer.Errors.Should().BeEmpty();
    }

    // Nested types

    public sealed class AuthStateProbe : ComponentBase
    {
        [CascadingParameter] public Task<AuthState>? AuthStateTask { get; set; }
    }
}
