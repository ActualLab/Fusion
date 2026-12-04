namespace ActualLab.Fusion.Tests;

public class SessionCommandExtTest
{
    [Fact]
    public void UseDefaultSessionShouldReplaceOnlyDefaultSession()
    {
        // arrange
        using var services = new ServiceCollection().AddFusion().Services.BuildServiceProvider();
        using var scope = services.CreateScope();
        var sessionResolver = scope.ServiceProvider.GetRequiredService<ISessionResolver>();
        var resolvedSession = new Session("resolved-session-id-0001");
        var explicitSession = new Session("explicit-session-id-0001");
        sessionResolver.Session = resolvedSession;

        // act
        var viaResolver = new SessionProbeCommand(Session.Default).UseDefaultSession(sessionResolver);
        var viaServices = new SessionProbeCommand(Session.Default).UseDefaultSession(scope.ServiceProvider);
        var keptViaResolver = new SessionProbeCommand(explicitSession).UseDefaultSession(sessionResolver);
        var keptViaServices = new SessionProbeCommand(explicitSession).UseDefaultSession(scope.ServiceProvider);

        // assert
        viaResolver.Session.Should().Be(resolvedSession);
        viaServices.Session.Should().Be(resolvedSession);
        keptViaResolver.Session.Should().Be(explicitSession);
        keptViaServices.Session.Should().Be(explicitSession);
    }

    [Fact]
    public void SetSessionShouldMutateAndReturnSameCommand()
    {
        var command = new SessionProbeCommand(Session.Default);
        var session = new Session("explicit-session-id-0002");

        // act
        var result = command.SetSession(session);

        // assert
        result.Should().BeSameAs(command);
        command.Session.Should().Be(session);
    }

    // Nested types

    public sealed record SessionProbeCommand(Session Session) : ISessionCommand<Unit>;
}
