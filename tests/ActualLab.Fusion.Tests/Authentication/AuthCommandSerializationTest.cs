using ActualLab.Fusion.Authentication;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests.Authentication;

public class AuthCommandSerializationTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void AuthCommandSerialization()
    {
        // arrange
        var user = new User("b", "bob").WithIdentity("g:1");
        var session = new Session("validSessionId");

        // act + assert: commands without options
        new AuthBackend_SignIn(session, user).PassThroughAllSerializers().User.Name.Should().Be(user.Name);
        new Auth_SignOut(session, true).PassThroughAllSerializers().Session.Should().Be(session);
        new Auth_EditUser(session, "X").PassThroughAllSerializers().Session.Should().Be(session);
        new AuthBackend_SetupSession(session, "a", "b").PassThroughAllSerializers().Session.Should().Be(session);

        // act + assert: commands with options
        var ss = new AuthBackend_SetupSession(session, "a", "b", PropertyBag.Empty.KeylessSet(true))
            .PassThroughAllSerializers();
        ss.Options.KeylessGet<bool>().Should().BeTrue();

        var sso = new AuthBackend_SetSessionOptions(session, PropertyBag.Empty.KeylessSet(true), 1)
            .PassThroughAllSerializers();
        sso.Options.KeylessGet<bool>().Should().BeTrue();
        sso.ExpectedVersion.Should().Be(1);
    }
}
