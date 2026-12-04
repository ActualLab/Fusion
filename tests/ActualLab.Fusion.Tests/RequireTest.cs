using System.Security;
using ActualLab.Fusion.Authentication;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests;

public class RequireTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void SimpleTest()
    {
        // act + assert: struct
        Assert.ThrowsAny<InvalidOperationException>(() => 0.Require());
        Assert.ThrowsAny<InvalidOperationException>(() => ((int?)null).Require());
        1.Require();
        ((int?)0).Require();

        // act + assert: object
        Assert.ThrowsAny<InvalidOperationException>(() => ((object)null!).Require());
        Assert.ThrowsAny<InvalidOperationException>(() => ((object?)null).Require());
        new object().Require();

        // act + assert: custom requirement
        var requirement = Requirement.New<int>(i => i != 1).With("Invalid {0}: {1}!", "int");
        Assert.ThrowsAny<InvalidOperationException>(() => 1.Require(requirement))
            .Message.Should().Be("Invalid int: 1!");
    }

    [Fact]
    public async Task TaskTest()
    {
        // act + assert: struct
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Task.FromResult(0).Require());
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Task.FromResult((int?)null).Require());
        await Task.FromResult(1).Require<Task<int>>();
        await Task.FromResult((int?)0).Require();

        // act + assert: object
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Task.FromResult((object?)null).Require());
        await Task.FromResult(new object())!.Require();

        // act + assert: custom requirement
        var requirement = Requirement.New<int>(i => i != 1).With("Invalid {0}: {1}!", "int");
        (await Assert.ThrowsAnyAsync<InvalidOperationException>(() => Task.FromResult(1).Require(requirement)))
            .Message.Should().Be("Invalid int: 1!");
    }

    [Fact]
    public async Task ValueTaskTest()
    {
        // act + assert: struct
        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => ValueTaskExt.FromResult(0).Require().AsTask());
        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => ValueTaskExt.FromResult((int?)null).Require().AsTask());
        await ValueTaskExt.FromResult(1).Require();
        await ValueTaskExt.FromResult((int?)0).Require();

        // act + assert: object
        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => ValueTaskExt.FromResult((object?)null).Require().AsTask());
        await ValueTaskExt.FromResult(new object())!.Require();

        // act + assert: custom requirement
        var requirement = Requirement.New<int>(i => i != 1).With("Invalid {0}: {1}!", "int");
        (await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => ValueTaskExt.FromResult(1).Require(requirement).AsTask())
            ).Message.Should().Be("Invalid int: 1!");
    }

    [Fact]
    public async Task UserTest()
    {
        // act + assert: an authenticated user
        var user = new User("thisIsUserId", "Bob");
        user.Require(User.MustBeAuthenticated);
        user.Require(User.MustBeAuthenticated & Requirement.New<User>(u => u?.Name == "Bob"));
        await Task.FromResult(user)!.Require(User.MustBeAuthenticated);
        await ValueTaskExt.FromResult(user)!.Require(User.MustBeAuthenticated);

        // act + assert: a guest
        user = User.NewGuest();
        Assert.ThrowsAny<SecurityException>(() => user.Require(User.MustBeAuthenticated));
        Assert.ThrowsAny<InvalidOperationException>(() => user.Require(Requirement.New<User>(u => u?.Name == "Bob")));
        Assert.ThrowsAny<InvalidOperationException>(() => user.Require(User.MustBeAuthenticated.With("Invalid!")))
            .Message.Should().Be("Invalid!");
        Assert.ThrowsAny<InvalidOperationException>(() => user.Require(User.MustBeAuthenticated.With("Invalid {0}!", "Author")))
            .Message.Should().Be("Invalid Author!");
        Assert.ThrowsAny<NotSupportedException>(() => user.Require(User.MustBeAuthenticated.With("Invalid!", m => new NotSupportedException(m))))
            .Message.Should().Be("Invalid!");
        Assert.ThrowsAny<NotSupportedException>(() => user.Require(User.MustBeAuthenticated.With(() => new NotSupportedException("!"))))
            .Message.Should().Be("!");

        await Assert.ThrowsAnyAsync<SecurityException>(() => Task.FromResult(user)!.Require(User.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(async () => await ValueTaskExt.FromResult(user)!.Require(User.MustBeAuthenticated));

        // act + assert: null
        user = null;
        Assert.ThrowsAny<SecurityException>(() => user.Require(User.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(() => Task.FromResult(user).Require(User.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(async () => await ValueTaskExt.FromResult(user)!.Require(User.MustBeAuthenticated));
    }

    [Fact]
    public async Task SessionAuthInfoTest()
    {
        // act + assert: authenticated
        var session = new Session("whatever-long-long-id");
        var authInfo = new SessionAuthInfo(session) { UserId = "1" };
        authInfo.Require(SessionAuthInfo.MustBeAuthenticated);
        await Task.FromResult(authInfo)!.Require(SessionAuthInfo.MustBeAuthenticated);
        await ValueTaskExt.FromResult(authInfo)!.Require(SessionAuthInfo.MustBeAuthenticated);

        // act + assert: unauthenticated
        authInfo = new SessionInfo(session);
        Assert.ThrowsAny<SecurityException>(() => authInfo.Require(SessionAuthInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(() => Task.FromResult(authInfo)!.Require(SessionAuthInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(async () => await ValueTaskExt.FromResult(authInfo)!.Require(SessionAuthInfo.MustBeAuthenticated));

        // act + assert: null
        authInfo = null;
        Assert.ThrowsAny<SecurityException>(() => authInfo.Require(SessionAuthInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(() => Task.FromResult(authInfo).Require(SessionAuthInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(async () => await ValueTaskExt.FromResult(authInfo)!.Require(SessionAuthInfo.MustBeAuthenticated));
    }

    [Fact]
    public async Task SessionInfoTest()
    {
        // act + assert: authenticated
        var session = new Session("whatever-long-long-id");
        var sessionInfo = new SessionInfo(session) { UserId = "1" };
        sessionInfo.Require(SessionInfo.MustBeAuthenticated);
        await Task.FromResult(sessionInfo)!.Require(SessionInfo.MustBeAuthenticated);
        await ValueTaskExt.FromResult(sessionInfo)!.Require(SessionInfo.MustBeAuthenticated);

        // act + assert: unauthenticated
        sessionInfo = new SessionInfo(session);
        Assert.ThrowsAny<SecurityException>(() => sessionInfo.Require(SessionInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(() => Task.FromResult(sessionInfo)!.Require(SessionInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(async () => await ValueTaskExt.FromResult(sessionInfo)!.Require(SessionInfo.MustBeAuthenticated));

        // act + assert: null
        sessionInfo = null;
        Assert.ThrowsAny<SecurityException>(() => sessionInfo.Require(SessionInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(() => Task.FromResult(sessionInfo)!.Require(SessionInfo.MustBeAuthenticated));
        await Assert.ThrowsAnyAsync<SecurityException>(async () => await ValueTaskExt.FromResult(sessionInfo)!.Require(SessionInfo.MustBeAuthenticated));
    }
}
