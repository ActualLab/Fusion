using System.Runtime.ExceptionServices;

namespace ActualLab.Fusion.Authentication.Internal;

/// <summary>
/// Helpers shared by the <see cref="IAuth"/> implementations.
/// </summary>
internal static class AuthInternals
{
    // Tries to sign out every session, and only then throws the errors, if any
    public static async Task SignOutAll(
        ICommander commander, IEnumerable<string> sessionIds, bool force, CancellationToken cancellationToken)
    {
        var errors = new List<Exception>();
        foreach (var sessionId in sessionIds) {
            cancellationToken.ThrowIfCancellationRequested(); // A completed command may ignore the cancellation
            var signOutCommand = new Auth_SignOut(new Session(sessionId), force);
            try {
                await commander.Call(signOutCommand, isOutermost: true, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (!e.IsCancellationOf(cancellationToken)) {
                errors.Add(e);
            }
        }
        if (errors.Count == 1)
            ExceptionDispatchInfo.Capture(errors[0]).Throw();
        if (errors.Count > 1)
            throw new AggregateException(errors);
    }
}
