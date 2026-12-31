using ActualLab.Conversion;
using ActualLab.Fusion.Authentication;
using ActualLab.Fusion.Authentication.Services;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.Tests.DbModel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ActualLab.Fusion.Tests.Authentication;

[Regression]
public class DbAuthServiceBuilderTest
{
    [Fact]
    public async Task ConfigureUserEntityResolverShouldKeepCustomQueryTransformer()
    {
        // arrange
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var services = new ServiceCollection();
        // ReSharper disable once AccessToDisposedClosure
        services.AddDbContextFactory<TestDbContext>(db => db.UseSqlite(connection));
        services.AddFusion().AddDbAuthService<TestDbContext, DbAuthSessionInfo, DbAuthUser, long>(
            auth => auth.ConfigureUserEntityResolver(_ => new() {
                QueryTransformer = users => users.Where(x => x.Name != "Hidden"),
            }));
        await using var provider = services.BuildServiceProvider();
        var dbContextFactory = provider.GetRequiredService<IDbContextFactory<TestDbContext>>();
        await using (var dbContext = dbContextFactory.CreateDbContext()) {
            await dbContext.Database.EnsureCreatedAsync();
            dbContext.AuthUsers.Add(NewUser(1, "Visible"));
            dbContext.AuthUsers.Add(NewUser(2, "Hidden"));
            await dbContext.SaveChangesAsync();
        }
        var resolver = provider.GetRequiredService<IDbEntityResolver<long, DbAuthUser>>();

        // act
        var visibleUser = await resolver.Get(DbShard.Single, 1);
        var hiddenUser = await resolver.Get(DbShard.Single, 2);

        // assert
        visibleUser!.Identities.Select(x => x.Id).Should().Equal("test:1");
        hiddenUser.Should().BeNull();
        return;

        static DbAuthUser NewUser(long id, string name) {
            var user = new DbAuthUser { Id = id, Name = name };
            user.Identities.Add(new DbUserIdentity<long> { Id = $"test:{id}", DbUserId = id });
            return user;
        }
    }

    [Theory]
    [InlineData("", true, true)]
    [InlineData("", false, false)]
    [InlineData("0", true, true)]
    [InlineData("0", false, false)]
    [InlineData("1", false, true)]
    [InlineData("x", true, false)]
    public void DbUserIdHandlerShouldAcceptNoneOnlyWhenItIsAllowed(string userId, bool allowNone, bool expected)
    {
        // arrange
        var handler = new DbUserIdHandler<long>(ConverterProvider.Default);

        // act
        var isParsed = handler.TryParse(userId, allowNone, out var result);

        // assert
        isParsed.Should().Be(expected);
        result.Should().Be(userId == "1" ? 1 : 0);
    }
}
