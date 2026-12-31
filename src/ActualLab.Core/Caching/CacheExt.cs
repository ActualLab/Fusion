namespace ActualLab.Caching;

/// <summary>
/// Extension methods for <see cref="IAsyncKeyResolver{TKey, TValue}"/>.
/// </summary>
public static class CacheExt
{
    public static async IAsyncEnumerable<TValue> GetManyAsync<TKey, TValue>(
        this IAsyncKeyResolver<TKey, TValue> cache,
        IAsyncEnumerable<TKey> keys,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where TKey : notnull
    {
        await foreach (var key in keys.WithCancellation(cancellationToken).ConfigureAwait(false)) {
            var valueOpt = await cache.TryGet(key, cancellationToken).ConfigureAwait(false);
            yield return valueOpt.IsSome(out var value) ? value : throw new KeyNotFoundException();
        }
    }

    public static async IAsyncEnumerable<Option<TValue>> TryGetManyAsync<TKey, TValue>(
        this IAsyncKeyResolver<TKey, TValue> cache,
        IAsyncEnumerable<TKey> keys,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
        where TKey : notnull
    {
        await foreach (var key in keys.WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return await cache.TryGet(key, cancellationToken).ConfigureAwait(false);
    }
}
