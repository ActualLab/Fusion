using System.Security;
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Authentication.Services;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Generators;
using ActualLab.Reflection;
using Microsoft.EntityFrameworkCore;
using User = ActualLab.Fusion.Authentication.User;

namespace ActualLab.Fusion.Tests.Authentication;

[RequiresDb("Sqlite")]
public class SqliteAuthServiceTest : AuthServiceTestBase
{
    public SqliteAuthServiceTest(ITestOutputHelper @out) : base(@out)
    {
        DbType = FusionTestDbType.Sqlite;
        UseRedisOperationLogChangeTracking = true;
    }
}

[RequiresDb("PostgreSql")]
public class PostgreSqlAuthServiceTest : AuthServiceTestBase
{
    public PostgreSqlAuthServiceTest(ITestOutputHelper @out) : base(@out)
        => DbType = FusionTestDbType.PostgreSql;
}

// PostgreSql classes get the Npgsql watcher by default; this one runs the Redis watcher on PostgreSql
[RequiresDb("PostgreSql"), RequiresRedis]
public class PostgreSqlRedisWatcherAuthServiceTest : AuthServiceTestBase
{
    public PostgreSqlRedisWatcherAuthServiceTest(ITestOutputHelper @out) : base(@out)
    {
        DbType = FusionTestDbType.PostgreSql;
        UseNpgsqlOperationLogChangeTracking = false;
    }
}

[RequiresDb("MariaDb")]
public class MariaDbAuthServiceTest : AuthServiceTestBase
{
    public MariaDbAuthServiceTest(ITestOutputHelper @out) : base(@out)
    {
        DbType = FusionTestDbType.MariaDb;
        UseRedisOperationLogChangeTracking = true;
    }
}

[RequiresDb("SqlServer")]
public class SqlServerAuthServiceTest : AuthServiceTestBase
{
    public SqlServerAuthServiceTest(ITestOutputHelper @out) : base(@out)
    {
        DbType = FusionTestDbType.SqlServer;
        UseRedisOperationLogChangeTracking = true;
    }
}

public class InMemoryAuthServiceTest : AuthServiceTestBase
{
    public InMemoryAuthServiceTest(ITestOutputHelper @out) : base(@out)
    {
        DbType = FusionTestDbType.InMemory;
        UseRedisOperationLogChangeTracking = true;
    }
}

public class InMemoryInMemoryAuthServiceTest : AuthServiceTestBase
{
    public InMemoryInMemoryAuthServiceTest(ITestOutputHelper @out) : base(@out)
    {
        DbType = FusionTestDbType.InMemory;
        UseInMemoryAuthService = true;
    }
}

public abstract class AuthServiceTestBase(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        if (isClient)
            return;

        services.AddSingleton<SignOutInterceptor>();
        services.AddCommander().AddHandlers<SignOutInterceptor>();
    }

    [Fact]
    public async Task ContainerConfigTest()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var hostId1 = WebServices.GetRequiredService<HostId>();
        var hostId2 = Services.GetRequiredService<HostId>();
        var notifier1 = WebServices.GetRequiredService<IOperationCompletionNotifier>();
        var notifier2 = Services.GetRequiredService<IOperationCompletionNotifier>();

        // assert
        hostId1.Should().NotBe(hostId2);
        hostId1.Id.Should().NotBe(hostId2.Id);
        notifier1.Should().NotBe(notifier2);

        // act + assert: auth service type
        var auth = Services.GetRequiredService<IAuth>();
        var tAuthService = typeof(DbAuthService<TestDbContext, DbAuthSessionInfo, DbAuthUser, long>);
        if (UseInMemoryAuthService)
            tAuthService = typeof(InMemoryAuthService);
        auth.GetType().NonProxyType().Should().Be(tAuthService);
    }

    [Fact]
    public async Task CreateUserTest()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var auth = Services.GetRequiredService<IAuth>();
        var authBackend = Services.GetRequiredService<IAuthBackend>();
        var authClient = ClientServices.GetRequiredService<IAuth>();

        // act + assert: unknown users
        for (var i = -100; i < 100; i++) {
            var user = await authBackend.GetUser(DbShard.Single, i.ToString());
            user.Should().BeNull();
        }

        // act + assert: create users
        var u1 = new User("Bob1").WithIdentity("g:1");
        var s1 = await CreateUser(u1);
        var u2 = new User("100500", "Bob2").WithIdentity("g:2");
        if (DbType == FusionTestDbType.SqlServer)
            u2 = u2 with { Id = "" }; // SQL Server doesn't support identity inserts by default
        var s2 = await CreateUser(u2);
        await Assert.ThrowsAsync<FormatException>(async () => {
            var s3 = await CreateUser(new User("invalid", "Bob3").WithIdentity("g:3"));
        });

        async Task<Session> CreateUser(User source)
        {
            var session = Session.New();
            await WebServices.Commander().Call(new AuthBackend_SignIn(session, source));

            var user = await authClient.GetUser(session);
            user.Should().NotBeNull();
            user!.Name.Should().Be(source.Name);
            long.TryParse(user.Id, out _).Should().BeTrue();
            user.Claims.Count.Should().Be(0);
            return session;
        }
    }

    [Fact]
    public async Task BasicTest1()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var commander = Services.Commander();
        var auth = Services.GetRequiredService<IAuth>();
        var webCommander = WebServices.Commander();
        var webAuth = WebServices.GetRequiredService<IAuth>();
        var authClient = ClientServices.GetRequiredService<IAuth>();
        var sessionA = Session.New();
        var sessionB = Session.New();
        var bob = new User("Bob").WithIdentity("g:1");

        // act + assert: sign in
        var session = sessionA;
        // Cached on the other host BEFORE the sign-in, so the sign-in has something stale to
        // invalidate there - without this the assertion below passes even when AuthBackend_SignIn's
        // invalidation never leaves the origin host
        var cOtherHostUser = UseInMemoryAuthService
            ? null
            : await Computed.Capture(() => auth.GetUser(session));
        cOtherHostUser?.Value.Should().BeNull();

        await webCommander.Call(new AuthBackend_SignIn(session, bob));
        var user = await webAuth.GetUser(session);
        user.Should().NotBeNull();
        user!.Name.Should().Be(bob.Name);
        long.TryParse(user.Id, out _).Should().BeTrue();
        user.Claims.Count.Should().Be(0);
        bob = user;

        // act + assert: edit the user name
        var newName = "Bobby";
        await webCommander.Call(new Auth_EditUser(session, newName));
        user = await webAuth.GetUser(session);
        user.Should().NotBeNull();
        user!.Name.Should().Be(newName);
        bob = bob with { Name = newName };

        // act + assert: the client sees the same user and sessions
        user = await authClient.GetUser(sessionA);
        user.Should().NotBeNull();
        user!.Id.Should().Be(bob.Id);
        user.ToClaimsPrincipal().Identity!.IsAuthenticated.Should().BeTrue();

        user = await authClient.GetUser(session);
        user.Should().NotBeNull();
        user!.Id.Should().Be(bob.Id);
        user.ToClaimsPrincipal().Identity!.IsAuthenticated.Should().BeTrue();

        // act + assert: the local service sees the same user and sessions
        if (!UseInMemoryAuthService) { // In-memory auth services don't share the state
            // The pre-sign-in capture must have been invalidated on this host too
            await cOtherHostUser!.When(x => x is not null).WaitAsync(TimeSpan.FromSeconds(5));
            user = await auth.GetUser(session);
            user.Should().NotBeNull();
            user!.Id.Should().Be(bob.Id);
            user.ToClaimsPrincipal().Identity!.IsAuthenticated.Should().BeTrue();
        }

        // act + assert: guest session
        user = await authClient.GetUser(sessionB);
        user.Should().BeNull();

        // act + assert: sign out
        session = sessionA;
        await WebServices.Commander().Call(new Auth_SignOut(session));
        user = await webAuth.GetUser(session);
        user.Should().BeNull();

        await Delay(0.5);
        user = await authClient.GetUser(session);
        user.Should().BeNull();
        if (!UseInMemoryAuthService) { // In-memory auth services don't share the state
            user = await auth.GetUser(session);
            user.Should().BeNull();
        }
    }

    [Fact]
    public async Task BasicTest2()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var commander = Services.Commander();
        var auth = Services.GetRequiredService<IAuth>();
        var webCommander = WebServices.Commander();
        var webAuth = WebServices.GetRequiredService<IAuth>();
        var webAuthBackend = WebServices.GetRequiredService<IAuthBackend>();
        var authClient = ClientServices.GetRequiredService<IAuth>();
        var sessionA = Session.New();
        var sessionB = Session.New();
        var bob = new User("Bob")
            .WithClaim("id", "bob")
            .WithClaim("id2", "bob")
            .WithIdentity("g:1");

        // act + assert: sign in
        var session = sessionA;
        // Cached on the other host BEFORE the sign-in, so the sign-in has something stale to
        // invalidate there - without this the assertion below passes even when AuthBackend_SignIn's
        // invalidation never leaves the origin host
        var cOtherHostUser = UseInMemoryAuthService
            ? null
            : await Computed.Capture(() => auth.GetUser(session));
        cOtherHostUser?.Value.Should().BeNull();

        await webCommander.Call(new AuthBackend_SignIn(session, bob));
        var user = await webAuth.GetUser(session);
        user.Should().NotBeNull();
        user!.Name.Should().Be(bob.Name);
        long.TryParse(user.Id, out _).Should().BeTrue();
        user.Claims.Count.Should().Be(2);
        user.Claims["id"].Should().Be("bob");
        _ = user.Identities.Single(); // Client-side users shouldn't have them

        // act + assert: sign in again with a changed claim
        bob = bob.WithClaim("id", "robert");
        await webCommander.Call(new AuthBackend_SignIn(session, bob));
        user = await webAuth.GetUser(session);
        user.Should().NotBeNull();
        user!.Claims.Count.Should().Be(2);
        user.Claims["id"].Should().Be("robert");

        // act + assert: server-side methods return the same user
        var sameUser = await webAuthBackend.GetUser(DbShard.Single, user.Id);
        sameUser!.Id.Should().Be(user.Id);
        sameUser.Name.Should().Be(user.Name);
        sameUser.Identities.Keys.Select(i => i.Id).Should().BeEquivalentTo("g:1");
        bob = user;

        // act + assert: the client sees the same user and sessions
        user = await authClient.GetUser(session);
        user.Should().NotBeNull();
        user!.Id.Should().Be(bob.Id);
        user.ToClaimsPrincipal().Identity!.IsAuthenticated.Should().BeTrue();
        user.Claims.Count.Should().Be(2);

        // act + assert: the local service sees the same user and sessions
        if (!UseInMemoryAuthService) { // In-memory auth services don't share the state
            // The pre-sign-in capture must have been invalidated on this host too
            await cOtherHostUser!.When(x => x is not null).WaitAsync(TimeSpan.FromSeconds(5));
            user = await auth.GetUser(session);
            user.Should().NotBeNull();
            user!.Id.Should().Be(bob.Id);
            user.ToClaimsPrincipal().Identity!.IsAuthenticated.Should().BeTrue();
        }

        // act + assert: guest session
        session = sessionB;
        user = await authClient.GetUser(session);
        user.Should().BeNull();

        // act + assert: sign out
        await webCommander.Call(new Auth_SignOut(sessionA));
        user = await webAuth.GetUser(sessionA);
        user.Should().BeNull();

        await Delay(0.5);
        user = await authClient.GetUser(sessionA);
        user.Should().BeNull();
        if (!UseInMemoryAuthService) { // In-memory auth services don't share the state
            user = await auth.GetUser(sessionA);
            user.Should().BeNull();
        }
    }

    [Fact]
    public async Task GuestTest1()
    {
        // arrange
        var auth = Services.GetRequiredService<IAuth>();

        // act
        var session = Session.New();
        var user = await auth.GetUser(session);

        // assert
        user.Should().BeNull();

        // act + assert: guest user
        user = user.OrGuest();
        user.Id.Should().Be("");
        user.ToClaimsPrincipal().Identity!.IsAuthenticated.Should().BeFalse();
        user.Identities.Count.Should().Be(0);
    }

    [Fact]
    public async Task GuestTest2()
    {
        // arrange
        var commander = Services.Commander();

        var session = Session.New();

        // act + assert
        await Assert.ThrowsAsync<InvalidOperationException>(async() => {
            try {
                var guest = new User("notANumber", "Guest").WithIdentity("n:1");
                await commander.Call(new AuthBackend_SignIn(session, guest));
            }
            catch (FormatException) {
                // Thrown by InMemoryAuthService
                throw new InvalidOperationException();
            }
        });
    }

    [Fact]
    public async Task EditTest()
    {
        // arrange
        var commander = Services.Commander();
        var auth = Services.GetRequiredService<IAuth>();

        // act + assert: sign in
        var session = Session.New();
        var bob = new User("Bob").WithIdentity("b:1");
        await commander.Call(new AuthBackend_SignIn(session, bob));
        var user = await auth.GetUser(session);
        user.Should().NotBeNull();
        user!.Name.Should().Be("Bob");

        // act + assert: edit
        await commander.Call(new Auth_EditUser(session, "John"));
        user = await auth.GetUser(session);
        user.Should().NotBeNull();
        user!.Name.Should().Be("John");
    }

    [Fact]
    public async Task GetUserSessionsIsInvalidatedWhenAnotherSessionIsUpdated()
    {
        // arrange
        // AuthBackend_SetupSession is the case that isolates the intermediate GetUserSessions
        // overload: its invalidation block touches GetUserSessions(shard, userId) but not
        // GetUser(shard, userId), so nothing else can invalidate the outer computed on its behalf.
        // A sign-out wouldn't prove anything - it invalidates GetUser too.
        var commander = Services.Commander();
        var auth = Services.GetRequiredService<IAuth>();
        var sessionA = Session.New();
        var sessionB = Session.New();

        var bob = new User("Bob").WithIdentity("g:1");
        await commander.Call(new AuthBackend_SignIn(sessionA, bob));
        await commander.Call(new AuthBackend_SignIn(sessionB, bob));

        // act + assert: capture
        var c = await Computed.Capture(() => auth.GetUserSessions(sessionA));
        c.Value.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash, sessionB.Hash);

        // act + assert: setup the other session
        await commander.Call(new AuthBackend_SetupSession(sessionB, "1.2.3.4", "TestAgent"));
        await c.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(5));

        c = await Computed.Capture(() => auth.GetUserSessions(sessionA));
        c.Value.Single(s => Equals(s.SessionHash, sessionB.Hash)).UserAgent.Should().Be("TestAgent");
    }

    [Theory, Regression]
    [InlineData(1)]
    [InlineData(2)]
    public async Task KickAllShouldSignOutOtherSessionsWhenSomeSignOutsFail(int failureCount)
    {
        // arrange
        var auth = Services.GetRequiredService<IAuth>();
        var sessions = await SignInMany(4);
        Services.GetRequiredService<SignOutInterceptor>().Handler = (callIndex, _) => {
            if (callIndex <= failureCount)
                throw new InvalidOperationException($"Failure {callIndex}.");
        };

        // act
        var kickAllCommand = new Auth_SignOut(sessions[0]) { KickAllUserSessions = true };
        var error = await Assert.ThrowsAnyAsync<Exception>(() => Services.Commander().Call(kickAllCommand));

        // assert
        if (failureCount == 1)
            error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("Failure 1.");
        else
            error.Should().BeOfType<AggregateException>().Which.InnerExceptions.Should().HaveCount(failureCount);
        var signedInCount = 0;
        foreach (var session in sessions)
            if (await auth.GetUser(session) is not null)
                signedInCount++;
        signedInCount.Should().Be(failureCount);
    }

    [Theory, Regression]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KickAllShouldStopOnCancellation(bool mustCompleteCurrentSignOut)
    {
        // arrange
        var sessions = await SignInMany(3);
        var interceptor = Services.GetRequiredService<SignOutInterceptor>();
        using var cts = new CancellationTokenSource();
        interceptor.Handler = (_, cancellationToken) => {
            // ReSharper disable once AccessToDisposedClosure
            cts.Cancel();
            if (!mustCompleteCurrentSignOut)
                cancellationToken.ThrowIfCancellationRequested();
        };
        interceptor.MustSkipHandlers = mustCompleteCurrentSignOut;

        // act
        var kickAllCommand = new Auth_SignOut(sessions[0]) { KickAllUserSessions = true };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Services.Commander().Call(kickAllCommand, cts.Token));

        // assert
        interceptor.CallCount.Should().Be(1);
    }

    [Fact, Regression]
    public async Task GetUserShouldExposeIdentitySecretsOnlyToBackend()
    {
        // arrange
        var auth = Services.GetRequiredService<IAuth>();
        var authBackend = Services.GetRequiredService<IAuthBackend>();
        var session = Session.New();
        var bob = new User("Bob")
            .WithIdentity("g:1", "secret1")
            .WithIdentity("m:2", "secret2")
            .WithIdentity("n:3");
        await Services.Commander().Call(new AuthBackend_SignIn(session, bob, "g:1"));

        // act
        var user = (await auth.GetUser(session))!;
        var backendUser = (await authBackend.GetUser(DbShard.Single, user.Id))!;

        // assert
        user.Identities.Keys.Should().BeEquivalentTo(bob.Identities.Keys);
        user.Identities.Values.Should().OnlyContain(x => x == "");
        backendUser.Identities.Should().BeEquivalentTo(bob.Identities);
    }

    [Fact]
    public async Task SessionOptionsTest()
    {
        // arrange
        var commander = Services.Commander();
        var auth = Services.GetRequiredService<IAuth>();

        // act + assert: setup session
        var session = Session.New();
        await commander.Call(new AuthBackend_SetupSession(
            session, "1.1.1.1", "TestAgent", PropertyBag.Empty.Set("a", 1)));
        var sessionInfo = await auth.GetSessionInfo(session);
        sessionInfo.Should().NotBeNull();
        sessionInfo!.Options["a"].Should().Be(1);

        // act + assert: set session options
        await commander.Call(new AuthBackend_SetSessionOptions(
            session, PropertyBag.Empty.Set("b", "x").KeylessSet(true), sessionInfo.Version));
        sessionInfo = await auth.GetSessionInfo(session);
        sessionInfo.Should().NotBeNull();
        sessionInfo!.Options.Count.Should().Be(2);
        sessionInfo.Options["a"].Should().BeNull();
        sessionInfo.Options["b"].Should().Be("x");
        sessionInfo.Options.KeylessGet<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task SignOutOfUnknownSessionMustNotWriteAnything()
    {
        // arrange
        if (UseInMemoryAuthService)
            return;

        var commander = Services.Commander();

        // act
        for (var i = 0; i < 10; i++)
            await commander.Call(new Auth_SignOut(Session.New()));

        // assert
        await using var dbContext = await CreateDbContext();
        (await EntityFrameworkQueryableExtensions.CountAsync(dbContext.AuthSessions)).Should().Be(0);
        (await EntityFrameworkQueryableExtensions.CountAsync(dbContext.Operations)).Should().Be(0);
        (await EntityFrameworkQueryableExtensions.CountAsync(dbContext.Events)).Should().Be(0);
    }

    [Fact]
    public async Task LongFlowTest()
    {
        // arrange
        var commander = Services.Commander();
        var auth = Services.GetRequiredService<IAuth>();
        var authBackend = Services.GetRequiredService<IAuthBackend>();
        var sessionA = Session.New();
        var sessionB = Session.New();

        // act + assert: no sessions
        var sessions = await auth.GetUserSessions(sessionA);
        sessions.Length.Should().Be(0);
        sessions = await auth.GetUserSessions(sessionB);
        sessions.Length.Should().Be(0);

        // act + assert: sign in to session A
        var bob = new User("Bob").WithIdentity("g:1");
        await commander.Call(new AuthBackend_SignIn(sessionA, bob));
        var user = await auth.GetUser(sessionA);
        user.Should().NotBeNull();
        user!.Name.Should().Be(bob.Name);
        bob = (await authBackend.GetUser(DbShard.Single, user.Id)).Require(User.MustBeAuthenticated);

        sessions = await auth.GetUserSessions(sessionA);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash);
        sessions = await auth.GetUserSessions(sessionB);
        sessions.Length.Should().Be(0);

        // act + assert: sign in to session B
        await commander.Call(new AuthBackend_SignIn(sessionB, bob));
        user = await auth.GetUser(sessionB);
        user.Should().NotBeNull();
        user!.Name.Should().Be(bob.Name);

        sessions = await auth.GetUserSessions(sessionA);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash, sessionB.Hash);
        sessions = await auth.GetUserSessions(sessionB);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash, sessionB.Hash);

        // act + assert: sign out of session A
        await commander.Call(new Auth_SignOut(sessionA));
        (await auth.IsSignOutForced(sessionB)).Should().BeFalse();
        user = await auth.GetUser(sessionA);
        user.Should().BeNull();

        sessions = await auth.GetUserSessions(sessionA);
        sessions.Length.Should().Be(0);
        sessions = await auth.GetUserSessions(sessionB);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionB.Hash);

        // act + assert: sign in to session A again
        await commander.Call(new AuthBackend_SignIn(sessionA, bob));
        user = await auth.GetUser(sessionA);
        user.Should().NotBeNull();
        user!.Name.Should().Be(bob.Name);

        sessions = await auth.GetUserSessions(sessionA);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash, sessionB.Hash);
        sessions = await auth.GetUserSessions(sessionB);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash, sessionB.Hash);

        // act + assert: forced sign-out of session B
        await commander.Call(new Auth_SignOut(sessionB, true));
        (await auth.IsSignOutForced(sessionB)).Should().BeTrue();
        (await auth.GetAuthInfo(sessionB))!.IsSignOutForced.Should().BeTrue();
        user = await auth.GetUser(sessionB);
        user.Should().BeNull();

        sessions = await auth.GetUserSessions(sessionA);
        sessions.Select(s => s.SessionHash).Should().BeEquivalentTo(sessionA.Hash);
        sessions = await auth.GetUserSessions(sessionB);
        sessions.Length.Should().Be(0);

        // act + assert: a forced sign-out blocks session B
        await Assert.ThrowsAsync<SecurityException>(async() => {
            _ = await auth.GetAuthInfo(sessionB);
            await commander.Call(new AuthBackend_SetupSession(sessionB));
        });

        await Assert.ThrowsAsync<SecurityException>(async() => {
            await commander.Call(new AuthBackend_SignIn(sessionB, bob));
        });
    }

    // Private methods

    private async Task<Session[]> SignInMany(int count)
    {
        var bob = new User("Bob").WithIdentity("g:1");
        var sessions = Enumerable.Range(0, count).Select(_ => Session.New()).ToArray();
        foreach (var session in sessions)
            await Services.Commander().Call(new AuthBackend_SignIn(session, bob));
        return sessions;
    }

    // Nested types

    public class SignOutInterceptor
    {
        public int CallCount { get; private set; }
        public Action<int, CancellationToken>? Handler { get; set; }
        public bool MustSkipHandlers { get; set; }

        [CommandFilter(Priority = 1000)]
        public Task OnSignOut(Auth_SignOut command, CommandContext context, CancellationToken cancellationToken)
        {
            var isKickCommand = command.KickAllUserSessions || !command.KickUserSessionHash.IsNullOrEmpty();
            if (!isKickCommand) {
                Handler?.Invoke(++CallCount, cancellationToken);
                if (MustSkipHandlers)
                    return Task.CompletedTask;
            }

            return context.InvokeRemainingHandlers(cancellationToken);
        }
    }
}
