using System.Buffers;
using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.EntityFramework.LogProcessing;
using ActualLab.Fusion.EntityFramework.Operations;
using ActualLab.Fusion.EntityFramework.Operations.LogProcessing;
using ActualLab.Tests.CommandR;
using ActualLab.Tests.CommandR.Services;
using Microsoft.EntityFrameworkCore;

namespace ActualLab.Tests.Audit;

[Regression]
public class PersistenceWorkerAuditRegressionTest : CommanderTestBase
{
    public PersistenceWorkerAuditRegressionTest(ITestOutputHelper @out) : base(@out)
        => UseDbContext = true;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EntityResolverShouldQueryOnlyTheKeysOfItsBatch(bool useContainsQuery)
    {
        // arrange
        var services = CreateServices();
        var dbContextFactory = services.GetRequiredService<IDbContextFactory<TestDbContext>>();
        await using (var dbContext = dbContextFactory.CreateDbContext()) {
            foreach (var id in new[] { "a", "b", "c", "stale" })
                dbContext.Users.Add(new User { Id = id, Name = id });
            await dbContext.SaveChangesAsync();
        }
        var loadedKeys = new List<string>();
        var settings = new DbEntityResolver<TestDbContext, string, User>.Options {
            PostProcessor = entities => loadedKeys.AddRange(entities.Keys),
        };
        await using var resolver = useContainsQuery
            ? new TestEntityResolver(settings, services)
            : new EqualsTestEntityResolver(settings, services);

        // act
        var users = await resolver.GetBatch("a", "b", "c");

        // assert
        users.Select(x => x?.Id).Should().Equal("a", "b", "c");
        loadedKeys.Should().BeEquivalentTo("a", "b", "c");
    }

    [Fact]
    public async Task OperationLogTrimmerShouldTrimWithoutExecuteDelete()
    {
        // arrange
        var services = CreateServices();
        var now = services.Clocks().SystemClock.Now.ToDateTime();
        var dbContextFactory = services.GetRequiredService<IDbContextFactory<TestDbContext>>();
        await using (var dbContext = dbContextFactory.CreateDbContext()) {
            dbContext.Operations.Add(new DbOperation { Uuid = "old", LoggedAt = now - TimeSpan.FromDays(1) });
            dbContext.Operations.Add(new DbOperation { Uuid = "new", LoggedAt = now });
            await dbContext.SaveChangesAsync();
        }
        var trimmer = new TestOperationLogTrimmer(new() { AllowExecuteDeleteAsync = false }, services);

        // act
        var count = await trimmer.TrimBatch();

        // assert
        count.Should().Be(1);
        await using (var dbContext = dbContextFactory.CreateDbContext())
            dbContext.Operations.ToList().Select(x => x.Uuid).Should().Equal("new");
    }

    [Fact]
    public async Task EventLogTrimmerShouldTrimWithoutExecuteDelete()
    {
        // arrange
        var services = CreateServices();
        var old = services.Clocks().SystemClock.Now.ToDateTime() - TimeSpan.FromDays(1);
        var dbContextFactory = services.GetRequiredService<IDbContextFactory<TestDbContext>>();
        await using (var dbContext = dbContextFactory.CreateDbContext()) {
            dbContext.Events.Add(NewEvent("processed", LogEntryState.Processed));
            dbContext.Events.Add(NewEvent("new", LogEntryState.New));
            await dbContext.SaveChangesAsync();
        }
        var trimmer = new TestEventLogTrimmer(new() { AllowExecuteDeleteAsync = false }, services);

        // act
        var count = await trimmer.TrimBatch();

        // assert
        count.Should().Be(1);
        await using (var dbContext = dbContextFactory.CreateDbContext())
            dbContext.Events.ToList().Select(x => x.Uuid).Should().Equal("new");
        return;

        DbEvent NewEvent(string uuid, LogEntryState state)
            => new() { Uuid = uuid, State = state, LoggedAt = old, DelayUntil = old };
    }

    // Nested types

    private class TestEntityResolver(
        DbEntityResolver<TestDbContext, string, User>.Options settings, IServiceProvider services
        ) : DbEntityResolver<TestDbContext, string, User>(settings, services)
    {
        public async Task<User?[]> GetBatch(params string[] keys)
        {
            var batch = keys.Select(x => new BatchProcessor<string, User?>.Item(x, default)).ToList();
            // Several arrays: ProcessBatch must get one with the stale keys even if something else rents one too
            var arrays = Enumerable.Range(0, 8).Select(_ => ArrayPool<string>.Shared.Rent(keys.Length)).ToList();
            foreach (var array in arrays) {
                array.AsSpan().Fill("stale");
                ArrayPool<string>.Shared.Return(array);
            }
            await ProcessBatch(DbShard.Single, batch, default);
            return await Task.WhenAll(batch.Select(x => x.ResultTask));
        }
    }

    private sealed class EqualsTestEntityResolver(
        DbEntityResolver<TestDbContext, string, User>.Options settings, IServiceProvider services
        ) : TestEntityResolver(settings, services)
    {
        protected override bool MustUseContainsQuery(Type type)
            => false;
    }

    private sealed class TestOperationLogTrimmer(
        DbOperationLogTrimmer<TestDbContext>.Options settings, IServiceProvider services
        ) : DbOperationLogTrimmer<TestDbContext>(settings, services)
    {
        public Task<long> TrimBatch()
            => TrimBatch(DbShard.Single, 10, default);
    }

    private sealed class TestEventLogTrimmer(
        DbEventLogTrimmer<TestDbContext>.Options settings, IServiceProvider services
        ) : DbEventLogTrimmer<TestDbContext>(settings, services)
    {
        public Task<long> TrimBatch()
            => TrimBatch(DbShard.Single, 10, default);
    }
}
