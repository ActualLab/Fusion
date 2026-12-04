using Microsoft.EntityFrameworkCore;
using ActualLab.Fusion.Tests.DbModel;

namespace ActualLab.Fusion.Tests;

public class DbContextTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    [Fact]
    public async Task BasicTest()
    {
        // act + assert: an empty DB
        await using var dbContext1 = await CreateDbContext();
        var count = await dbContext1.Users.AsQueryable().CountAsync();
        count.Should().Be(0);

        // act: add rows
        var u1 = new DbUser() {
            Id = 1,
            Name = "realDonaldTrump"
        };

        var c1 = new DbChat() {
            Id = 2,
            Author = u1,
            Title = "Chinese Corona"
        };

        var m1 = new DbMessage() {
            Id = 3,
            Text = "Covfefe",
            Author = u1,
            Chat = c1,
        };

        await dbContext1.AddRangeAsync(u1, c1, m1);
        await dbContext1.SaveChangesAsync();

        // assert
        await using var dbContext2 = await CreateDbContext();
        (await dbContext2.Users.AsQueryable().CountAsync()).Should().Be(1);
        (await dbContext2.Messages.AsQueryable().CountAsync()).Should().Be(1);
        u1 = await dbContext2.Users.FindAsync(u1.Id);
        u1!.Name.Should().Be("realDonaldTrump");

        m1 = await dbContext2.Messages.AsQueryable()
            .Include(p => p.Author)
            .SingleAsync();
        m1.Author.Id.Should().Be(u1.Id);
    }
}
