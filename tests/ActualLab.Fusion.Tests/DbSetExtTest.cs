using System.ComponentModel.DataAnnotations.Schema;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace ActualLab.Fusion.Tests;

public class DbSetExtTest
{
    [Fact]
    public void GetDbContextAndGetTableNameShouldReadDbSetModel()
    {
        // arrange
        using var dbContext = NewDbContext(useHintFormatter: false);

        // act
        var owner = dbContext.Items.GetDbContext();
        var tableName = dbContext.Items.GetTableName();

        // assert
        owner.Should().BeSameAs(dbContext);
        tableName.Should().Be("hint_items");
    }

    [Fact]
    public void WithHintsShouldReturnDbSetWhenNoFormatterIsRegistered()
    {
        // arrange
        using var dbContext = NewDbContext(useHintFormatter: false);
        var items = dbContext.Items;

        // act
        var queries = new[] {
            items.ForUpdate(),
            items.ForNoKeyUpdateSkipLocked(),
            items.WithHints(DbLockingHint.Share, DbWaitHint.NoWait, DbWaitHint.SkipLocked),
            items.WithHints(DbLockingHint.Share, DbWaitHint.NoWait, DbWaitHint.SkipLocked, DbLockingHint.Update),
        };

        // assert
        queries.Should().AllSatisfy(q => q.Should().BeSameAs(items));
    }

    [Fact]
    public void WithHintsShouldPassHintsToFormatter()
    {
        // arrange
        using var dbContext = NewDbContext(useHintFormatter: true);
        var items = dbContext.Items;
        var formatter = (RecordingDbHintFormatter)items.GetInfrastructure().GetRequiredService<IDbHintFormatter>();

        // act
        var calls = new[] {
            Record(() => items.ForShare()),
            Record(() => items.ForKeyShare()),
            Record(() => items.ForUpdate()),
            Record(() => items.ForNoKeyUpdate()),
            Record(() => items.ForUpdateSkipLocked()),
            Record(() => items.ForNoKeyUpdateSkipLocked()),
            Record(() => items.WithHints(DbLockingHint.Share, DbWaitHint.NoWait, DbWaitHint.SkipLocked)),
            Record(() => items.WithHints(DbHintSet.UpdateSkipLocked.Append(DbWaitHint.NoWait).ToArray())),
        };
        var emptyHintsQuery = items.WithHints(DbHintSet.Empty);

        // assert
        calls.Should().AllSatisfy(c => c.Query.Should().NotBeSameAs(items));
        calls.Select(c => c.Hints).Should().BeEquivalentTo(
            new DbHint[][] {
                [DbLockingHint.Share],
                [DbLockingHint.KeyShare],
                [DbLockingHint.Update],
                [DbLockingHint.NoKeyUpdate],
                [DbLockingHint.Update, DbWaitHint.SkipLocked],
                [DbLockingHint.NoKeyUpdate, DbWaitHint.SkipLocked],
                [DbLockingHint.Share, DbWaitHint.NoWait, DbWaitHint.SkipLocked],
                [DbLockingHint.Update, DbWaitHint.SkipLocked, DbWaitHint.NoWait],
            },
            o => o.WithStrictOrdering());
        emptyHintsQuery.Should().BeSameAs(items);
        return;

        (IQueryable<HintItem> Query, DbHint[] Hints) Record(Func<IQueryable<HintItem>> apply)
        {
            var query = apply.Invoke();
            return (query, formatter.LastHints);
        }
    }

    [Fact]
    public void UseHintFormatterShouldRegisterTheConfiguredFormatter()
    {
        // arrange
        using var dbContext = NewDbContext(useHintFormatter: true);

        // act
        var formatter = (RecordingDbHintFormatter)dbContext.Items.GetInfrastructure().GetRequiredService<IDbHintFormatter>();

        // assert
        formatter.IsConfigured.Should().BeTrue();
    }

    private static HintDbContext NewDbContext(bool useHintFormatter)
    {
        var builder = new DbContextOptionsBuilder<HintDbContext>().UseSqlite("Data Source=:memory:");
        if (useHintFormatter)
            builder.UseHintFormatter<RecordingDbHintFormatter>();
        return new HintDbContext(builder.Options);
    }

    // Nested types

    [Table("hint_items")]
    public sealed class HintItem
    {
        public long Id { get; set; }
    }

    public sealed class HintDbContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<HintItem> Items { get; private set; } = null!;
    }

    public sealed class RecordingDbHintFormatter : DbHintFormatter
    {
        public DbHint[] LastHints { get; private set; } = [];
        public bool IsConfigured { get; private set; }

        public override void Configure(IServiceCollection services)
            => IsConfigured = true;

        public override IQueryable<T> Apply<T>(DbSet<T> dbSet, ref RefArrayPoolBuffer<DbHint> hints)
        {
            LastHints = hints.WrittenSpan.ToArray();
            return Queryable.Where(dbSet, _ => true);
        }
    }
}
