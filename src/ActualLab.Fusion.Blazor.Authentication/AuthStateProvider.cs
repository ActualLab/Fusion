using Microsoft.AspNetCore.Components.Authorization;
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.UI;

namespace ActualLab.Fusion.Blazor.Authentication;

/// <summary>
/// Blazor <see cref="AuthenticationStateProvider"/> backed by Fusion's <see cref="IAuth"/>
/// that automatically updates when the user's authentication state changes.
/// </summary>
public sealed class AuthStateProvider : AuthenticationStateProvider, IDisposable
{
    /// <summary>
    /// Configuration options for <see cref="AuthStateProvider"/>.
    /// </summary>
    public record Options
    {
        public static Options Default { get; set; } = new();

        public IUpdateDelayer UpdateDelayer { get; init; }

        public Options()
        {
            var updateDelayer = FixedDelayer.NextTick; // Must be small, otherwise the auth delay will be percievable
            UpdateDelayer = updateDelayer with {
                RetryDelays = updateDelayer.RetryDelays with { Max = TimeSpan.FromSeconds(10) },
            };
        }
    };

#if NET9_0_OR_GREATER
    private readonly Lock _lock = new();
#else
    private readonly object _lock = new();
#endif
    private Session? _session;
    private Task<AuthState> _authStateTask;
    private Task<AuthenticationState> _authenticationStateTask;

    private IServiceProvider Services { get; }
    private IAuth Auth { get; }
    private ISessionResolver SessionResolver { get; }
    private UIActionTracker UIActionTracker { get; }

    public ComputedState<AuthState> ComputedState { get; }

    public AuthStateProvider(Options settings, IServiceProvider services)
    {
        Services = services;
        SessionResolver = services.GetRequiredService<ISessionResolver>();
        Auth = services.GetRequiredService<IAuth>();
        UIActionTracker = services.UIActionTracker();

        var initialAuthState = new AuthState();
        lock (_lock) {
            _authStateTask = Task.FromResult(initialAuthState);
            _authenticationStateTask = Task.FromResult((AuthenticationState)initialAuthState);
        }
        var stateOptions = new ComputedState<AuthState>.Options() {
            InitialValue = initialAuthState,
            UpdateDelayer = settings.UpdateDelayer,
            EventConfigurator = state => state.AddEventHandler(StateEventKind.Updated, OnStateChanged),
            FlowExecutionContext = true, // To preserve current culture
        };
        ComputedState = services.StateFactory().NewComputed(stateOptions, ComputeState);
    }

    public void Dispose()
        => ComputedState.Dispose();

    public override Task<AuthenticationState> GetAuthenticationStateAsync()
        => _authenticationStateTask;

    internal Task<AuthState> GetAuthState()
        => Volatile.Read(ref _authStateTask);

    private async Task<AuthState> ComputeState(CancellationToken cancellationToken)
    {
        // We have to use ISessionResolver.GetSession() here
        _session ??= await SessionResolver.GetSession(cancellationToken).ConfigureAwait(false);
        var user = await Auth.GetUser(_session, cancellationToken).ConfigureAwait(false);
        // AuthService.GetUser checks for forced sign-out as well, so
        // we should explicitly query its state for unauthenticated users only
        var isSignOutForced = user is null
            && await Auth.IsSignOutForced(_session, cancellationToken).ConfigureAwait(false);
        return new AuthState(user, isSignOutForced);
    }

    private void OnStateChanged(State state, StateEventKind eventKind)
        => _ = Task.Run(() => {
            var typedState = (IState<AuthState>)state;
            Task<AuthState> authStateTask;
            Task<AuthenticationState> authenticationStateTask;
            lock (_lock) {
                var authState = typedState.LastNonErrorValue;
                var oldAuthState = _authStateTask.GetAwaiter().GetResult();
                if (authState.IsIdenticalTo(oldAuthState))
                    return;

                authStateTask = Task.FromResult(authState);
                authenticationStateTask = Task.FromResult((AuthenticationState)authState);
                // Release: GetAuthState and GetAuthenticationStateAsync read these fields without the lock
                Volatile.Write(ref _authStateTask, authStateTask);
                Volatile.Write(ref _authenticationStateTask, authenticationStateTask);
            }

            NotifyAuthenticationStateChanged(authenticationStateTask);
            var clock = UIActionTracker.Clock;
            var action = new UIAction<AuthState>(new ChangeAuthStateUICommand(), clock, authStateTask, default);
            UIActionTracker.Register(action);
        });
}
