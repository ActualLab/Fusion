using System.Text;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.Internal;
using Microsoft.EntityFrameworkCore;

namespace ActualLab.Fusion.Tests;

public class DbHintFormatterTest
{
    [Fact]
    public void FormatHintShouldMapKnownAndCustomHints()
    {
        // arrange
        var formatter = new TestDbHintFormatter();

        // act
        var update = formatter.Format(DbLockingHint.Update);
        var custom = formatter.Format(new DbCustomHint("WITH (NOLOCK)"));
        var unsupported = () => formatter.Format(DbWaitHint.NoWait);

        // assert
        update.Should().Be("FOR UPDATE");
        custom.Should().Be("WITH (NOLOCK)");
        unsupported.Should().Throw<NotSupportedException>().WithMessage("*NoWait*");
    }

    [Fact]
    public void FormatTableNameToShouldQuoteTableName()
    {
        // arrange
        var formatter = new TestDbHintFormatter();

        // act
        var tableName = formatter.FormatTableName("Users");

        // assert
        tableName.Should().Be("\"Users\"");
    }

    [Fact]
    public void DbHintsShouldHaveValueSemantics()
    {
        // act
        var custom1 = new DbCustomHint("x");
        var custom2 = new DbCustomHint("x");

        // assert
        custom1.Should().Be(custom2);
        custom1.Should().NotBe(new DbCustomHint("y"));
        DbLockingHint.Update.Should().Be(new DbLockingHint("Update"));
        DbHintSet.Empty.Should().BeEmpty();
        DbHintSet.Update.Should().Equal(DbLockingHint.Update);
        DbHintSet.UpdateSkipLocked.Should().Equal(DbLockingHint.Update, DbWaitHint.SkipLocked);
    }

    // Nested types

    private sealed class TestDbHintFormatter : DbHintFormatter
    {
        public TestDbHintFormatter()
            => DbHintToSql = new() { { DbLockingHint.Update, "FOR UPDATE" } };

        public override IQueryable<T> Apply<T>(DbSet<T> dbSet, ref RefArrayPoolBuffer<DbHint> hints)
            => throw new NotSupportedException();

        public string Format(DbHint hint)
            => FormatHint(hint);

        public string FormatTableName(string tableName)
        {
            var sb = new StringBuilder();
            FormatTableNameTo(sb, tableName);
            return sb.ToString();
        }
    }
}
