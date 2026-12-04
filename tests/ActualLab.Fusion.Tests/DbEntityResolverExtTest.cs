using System.Linq.Expressions;
using ActualLab.Fusion.EntityFramework;

namespace ActualLab.Fusion.Tests;

public class DbEntityResolverExtTest
{
    [Fact]
    public async Task GetShouldUseSingleShard()
    {
        // arrange
        var resolver = new TestResolver();

        // act
        var entity = await resolver.Get(5L);

        // assert
        entity.Should().Be(new Entity(5));
        resolver.Calls.Should().Equal((DbShard.Single, 5L));
    }

    [Fact]
    public async Task GetManyShouldDeduplicateKeysAndSkipMissingEntities()
    {
        // arrange
        var resolver = new TestResolver();

        // act
        var singleShardEntities = await resolver.GetMany([1L, 2L, 1L, -1L]);
        var shardEntities = await resolver.GetMany("shard1", [3L]);

        // assert
        singleShardEntities.Should().BeEquivalentTo(new Dictionary<long, Entity> {
            [1] = new(1),
            [2] = new(2),
        });
        shardEntities.Should().BeEquivalentTo(new Dictionary<long, Entity> { [3] = new(3) });
        resolver.Calls.Should().BeEquivalentTo([
            (DbShard.Single, 1L),
            (DbShard.Single, 2L),
            (DbShard.Single, -1L),
            ("shard1", 3L),
        ]);
    }

    // Nested types

    public sealed record Entity(long Id);

    private sealed class TestResolver : IDbEntityResolver<long, Entity>
    {
        private readonly List<(string Shard, long Key)> _calls = [];

        public Func<Entity, long> KeyExtractor { get; init; } = x => x.Id;
        public Expression<Func<Entity, long>> KeyExtractorExpression { get; init; } = x => x.Id;

        public List<(string Shard, long Key)> Calls {
            get {
                lock (_calls)
                    return _calls.ToList();
            }
        }

        public Task<Entity?> Get(string shard, long key, CancellationToken cancellationToken = default)
        {
            lock (_calls)
                _calls.Add((shard, key));
            return Task.FromResult(key > 0 ? new Entity(key) : null);
        }
    }
}
