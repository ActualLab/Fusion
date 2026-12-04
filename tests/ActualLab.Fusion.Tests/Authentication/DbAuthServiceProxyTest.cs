using ActualLab.Fusion.Authentication.Services;
using ActualLab.Fusion.Tests.DbModel;
using ActualLab.Interception;
using ActualLab.Tests;

namespace ActualLab.Fusion.Tests.Authentication;

public class DbAuthServiceProxyTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void OneArgTest()
    {
        // arrange
        var type = typeof(DbAuthService<TestDbContext>);

        // act + assert
        Proxies.TryGetProxyType(type).Should().BeNull();
    }

    [Fact]
    public void ThreeArgTest()
    {
        // arrange
        var type = typeof(DbAuthService<TestDbContext, DbSessionInfo<string>, DbUser<string>, string>);

        // act
        var proxyType = Proxies.GetProxyType(type);

        // assert
        proxyType.Should().BeAssignableTo(type);
    }
}
