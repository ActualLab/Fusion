using System.Security;
using System.Security.Claims;
using ActualLab.Api;
using ActualLab.Fusion.Authentication;

namespace ActualLab.Fusion.Tests.Authentication;

public class UserPropertiesTest : FusionTestBase
{
    public UserPropertiesTest(ITestOutputHelper @out) : base(@out)
        => DbType = FusionTestDbType.InMemory;

    [Fact]
    public void BasicTest()
    {
        // act + assert: a named user
        var user = new User("none", "none");
        var cp = user.ToClaimsPrincipal();
        cp.Claims.Count().Should().Be(3);
        var ci = cp.Identities.Single();
        ci.IsAuthenticated.Should().BeTrue();

        // act + assert: a claim and an identity
        user = user
            .WithClaim("a", "b")
            .WithIdentity("Google/1", "Secret");
        user.Claims.Should().BeEquivalentTo(new [] {
            KeyValuePair.Create("a", "b")
        });
        var uid = user.Identities.Keys.Single();
        var (authType, userId) = uid;
        authType.Should().Be("Google");
        userId.Should().Be("1");
        user.Identities[uid].Should().Be("Secret");

        // act + assert: claims principal
        cp = user.ToClaimsPrincipal();
        cp.Claims.Count().Should().Be(4);
        ci = cp.Identities.Single();
        ci.IsAuthenticated.Should().BeTrue();
        cp.Identity.Should().BeSameAs(ci);

        // act + assert: guest
        user = User.NewGuest();
        user.Name.Should().Be(User.GuestName);
        user.IsGuest().Should().BeTrue();
        user.Claims.Count.Should().Be(0);
        user.Identities.Count.Should().Be(0);
        cp = user.ToClaimsPrincipal();
        var nameClaim = cp.Claims.Single();
        nameClaim.Type.Should().Be(ClaimTypes.Name);
        nameClaim.Value.Should().Be(user.Name);
        ci = cp.Identities.Single();
        ci.IsAuthenticated.Should().BeFalse();
        cp.Identity.Should().BeSameAs(ci);

        cp.Identity!.IsAuthenticated.Should().BeFalse();
    }

    [Fact]
    public void ToClientSideUserMustNotMutateSharedState()
    {
        // arrange
        var alice = new User("alice", "Alice").WithIdentity("Google/1", "AliceSecret");
        var bob = new User("bob", "Bob").WithIdentity("Github/2", "BobSecret");

        // act
        var maskedAlice = alice.ToClientSideUser();
        var maskedBob = bob.ToClientSideUser();

        // assert
        maskedAlice.Identities.Should().NotBeSameAs(maskedBob.Identities);
        maskedAlice.Identities.Keys.Single().Id.Should().Be("Google/<hidden>");
        maskedBob.Identities.Keys.Single().Id.Should().Be("Github/<hidden>");

        User.NewGuest().Identities.Count.Should().Be(0);
        new User("carol", "Carol").Identities.Count.Should().Be(0);
    }

    [Fact]
    public void ParseTest()
    {
        // arrange
        (string AuthType, string UserId) Parse(UserIdentity userIdentity) {
            var (authType, userId) = userIdentity;
            return (authType, userId);
        }

        // act + assert
        Parse("1").Should().Be((UserIdentity.DefaultSchema, "1"));
        Parse("1/2").Should().Be(("1", "2"));
        Parse("1\\/2").Should().Be((UserIdentity.DefaultSchema, "1/2"));
    }

    [Fact]
    public void MustExistRequirementTest()
    {
        Assert.Throws<SecurityException>(() => ((User?) null).Require())
            .Message.Should().Contain("sign-in");
    }
}
