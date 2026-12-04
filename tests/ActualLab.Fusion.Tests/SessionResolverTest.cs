using ActualLab.Fusion.Authentication;
using ActualLab.Generators;

namespace ActualLab.Fusion.Tests;

public class SessionResolverTest
{
    [Fact]
    public void BasicTest()
    {
        // arrange
        var services = new ServiceCollection()
            .AddFusion(fusion => {
                fusion.AddInMemoryAuthService();
            })
            .BuildServiceProvider();

        var session = new Session(RandomStringGenerator.Default.Next());

        // act + assert: the root container
        var c = (IServiceProvider)services;
        c.IsScoped().Should().BeFalse();

        var sp = c.GetRequiredService<ISessionResolver>();
        c.GetRequiredService<ISessionResolver>().Should().Be(sp);
        sp.HasSession.Should().BeFalse();
        sp.SessionTask.IsCompleted.Should().BeFalse();
        Assert.Throws<InvalidOperationException>(() => c.GetRequiredService<Session>());
        Assert.Throws<InvalidOperationException>(() => sp.Session = session);
        sp.HasSession.Should().BeFalse();
        sp.SessionTask.IsCompleted.Should().BeFalse();

        // act + assert: a scope
        using var scope = c.CreateScope();
        c = scope.ServiceProvider;
        c.IsScoped().Should().BeTrue();

        sp = c.GetRequiredService<ISessionResolver>();
        c.GetRequiredService<ISessionResolver>().Should().Be(sp);
        sp.HasSession.Should().BeFalse();
        sp.SessionTask.IsCompleted.Should().BeFalse();
        Assert.Throws<InvalidOperationException>(() => c.GetRequiredService<Session>());
        sp.Session = session;
        sp.HasSession.Should().BeTrue();
        sp.SessionTask.IsCompleted.Should().BeTrue();
        c.GetRequiredService<Session>().Should().Be(session);
    }
}
