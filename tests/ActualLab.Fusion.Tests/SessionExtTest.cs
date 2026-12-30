namespace ActualLab.Fusion.Tests;

public class SessionExtTest
{
    [Fact, Regression]
    public void InvalidSessionIdErrorShouldNotContainTheId()
    {
        // act
        var error = Assert.ThrowsAny<Exception>(() => new Session("short"));

        // assert
        error.Message.Should().NotContain("short");
    }

    [Fact]
    public void PredicatesShouldClassifySessions()
    {
        var session = new Session("explicit-session-id-0003");
        Session? missingSession = null;

        // act
        var results = new[] {
            Session.Default.IsDefault(), Session.Default.IsValid(),
            session.IsDefault(), session.IsValid(),
            missingSession.IsDefault(), missingSession.IsValid(),
        };

        // assert
        results.Should().Equal(true, false, false, true, false, false);
        session.RequireValid().Should().BeSameAs(session);
        Assert.Throws<ArgumentOutOfRangeException>(() => Session.Default.RequireValid());
        Assert.Throws<ArgumentOutOfRangeException>(() => missingSession.RequireValid());
    }

    [Fact]
    public void ResolveDefaultShouldUseSessionResolverOnlyForDefaultSession()
    {
        // arrange
        using var services = new ServiceCollection().AddFusion().Services.BuildServiceProvider();
        using var scope = services.CreateScope();
        var sessionResolver = scope.ServiceProvider.GetRequiredService<ISessionResolver>();
        var resolvedSession = new Session("resolved-session-id-0003");
        var explicitSession = new Session("explicit-session-id-0004");
        sessionResolver.Session = resolvedSession;

        // act
        var viaResolver = Session.Default.ResolveDefault(sessionResolver);
        var viaServices = Session.Default.ResolveDefault(scope.ServiceProvider);
        var keptViaResolver = explicitSession.ResolveDefault(sessionResolver);
        var keptViaServices = explicitSession.ResolveDefault(scope.ServiceProvider);

        // assert
        viaResolver.Should().BeSameAs(resolvedSession);
        viaServices.Should().BeSameAs(resolvedSession);
        keptViaResolver.Should().BeSameAs(explicitSession);
        keptViaServices.Should().BeSameAs(explicitSession);
        Assert.Throws<ArgumentOutOfRangeException>(() => ((Session?)null).ResolveDefault(sessionResolver));
    }
}
