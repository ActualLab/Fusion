namespace ActualLab.Collections.Slim;

/// <summary>
/// A compact <see cref="IRefHashSetSlim{T}"/> that stores up to 1 reference item inline
/// before falling back to a <see cref="HashSet{T}"/>.
/// </summary>
public struct RefHashSetSlim1<T> : IRefHashSetSlim<T>
    where T : class
{
    private T? _item;
    private HashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            if (HasSet) return _set!.Count;
            if (_item is null) return 0;
            return 1;
        }
    }

    public readonly bool Contains(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Contains(item);
        if (_item == item) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Add(item);

        // Item 1
        if (_item is null) {
            _item = item;
            return true;
        }
        if (_item == item) return false;

        _set = new HashSet<T>(ReferenceEqualityComparer<T>.Instance) {
            _item, item
        };
        _item = default!;
        return true;
    }

    public bool Remove(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Remove(item);

        // Item 1
        if (_item is null) return false;
        if (_item == item) {
            _item = default!;
            return true;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Clear()
    {
        _set = null;
        _item = default!;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_item is null) yield break;
            yield return _item;
        }
    }

    public readonly void Apply<TState>(TState state, Action<TState, T> action)
    {
        if (HasSet) {
            foreach (var item in _set!)
                action(state, item);
            return;
        }
        if (_item is null) return;
        action(state, _item);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_item is null) return;
        aggregator(ref state, _item);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_item is null) return state;
        state = aggregator(state, _item);
        return state;
    }

    public readonly void CopyTo(Span<T> target)
    {
        var index = 0;
        if (HasSet) {
            foreach (var item in _set!)
                target[index++] = item;
            return;
        }
        if (_item is null) return;
        target[index] = _item;
    }
}

/// <summary>
/// A compact <see cref="IRefHashSetSlim{T}"/> that stores up to 2 reference items inline
/// before falling back to a <see cref="HashSet{T}"/>.
/// </summary>
public struct RefHashSetSlim2<T> : IRefHashSetSlim<T>
    where T : class
{
    private (T?, T?) _tuple;
    private HashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            if (HasSet) return _set!.Count;
            if (_tuple.Item1 is null) return 0;
            if (_tuple.Item2 is null) return 1;
            return 2;
        }
    }

    public readonly bool Contains(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Contains(item);
        if (_tuple.Item1 == item) return true;
        if (_tuple.Item2 == item) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Add(item);

        // Item 1
        if (_tuple.Item1 is null) {
            _tuple.Item1 = item;
            return true;
        }
        if (_tuple.Item1 == item) return false;

        // Item 2
        if (_tuple.Item2 is null) {
            _tuple.Item2 = item;
            return true;
        }
        if (_tuple.Item2 == item) return false;

        _set = new HashSet<T>(ReferenceEqualityComparer<T>.Instance) {
            _tuple.Item1, _tuple.Item2, item
        };
        _tuple = default;
        return true;
    }

    public bool Remove(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Remove(item);

        // Item 1
        if (_tuple.Item1 is null) return false;
        if (_tuple.Item1 == item) {
            _tuple = (_tuple.Item2, default!)!;
            return true;
        }

        // Item 2
        if (_tuple.Item2 is null) return false;
        if (_tuple.Item2 == item) {
            _tuple = (_tuple.Item1, default!)!;
            return true;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Clear()
    {
        _set = null;
        _tuple = default;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_tuple.Item1 is null) yield break;
            yield return _tuple.Item1;
            if (_tuple.Item2 is null) yield break;
            yield return _tuple.Item2;
        }
    }

    public readonly void Apply<TState>(TState state, Action<TState, T> action)
    {
        if (HasSet) {
            foreach (var item in _set!)
                action(state, item);
            return;
        }
        if (_tuple.Item1 is null) return;
        action(state, _tuple.Item1);
        if (_tuple.Item2 is null) return;
        action(state, _tuple.Item2);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_tuple.Item1 is null) return;
        aggregator(ref state, _tuple.Item1);
        if (_tuple.Item2 is null) return;
        aggregator(ref state, _tuple.Item2);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_tuple.Item1 is null) return state;
        state = aggregator(state, _tuple.Item1);
        if (_tuple.Item2 is null) return state;
        state = aggregator(state, _tuple.Item2);
        return state;
    }

    public readonly void CopyTo(Span<T> target)
    {
        var index = 0;
        if (HasSet) {
            foreach (var item in _set!)
                target[index++] = item;
            return;
        }
        if (_tuple.Item1 is null) return;
        target[index++] = _tuple.Item1;
        if (_tuple.Item2 is null) return;
        target[index] = _tuple.Item2;
    }
}

/// <summary>
/// A compact <see cref="IRefHashSetSlim{T}"/> that stores up to 3 reference items inline
/// before falling back to a <see cref="HashSet{T}"/>.
/// </summary>
public struct RefHashSetSlim3<T> : IRefHashSetSlim<T>
    where T : class
{
    private (T?, T?, T?) _tuple;
    private HashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            if (HasSet) return _set!.Count;
            if (_tuple.Item1 is null) return 0;
            if (_tuple.Item2 is null) return 1;
            if (_tuple.Item3 is null) return 2;
            return 3;
        }
    }

    public readonly bool Contains(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Contains(item);
        if (_tuple.Item1 == item) return true;
        if (_tuple.Item2 == item) return true;
        if (_tuple.Item3 == item) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Add(item);

        // Item 1
        if (_tuple.Item1 is null) {
            _tuple.Item1 = item;
            return true;
        }
        if (_tuple.Item1 == item) return false;

        // Item 2
        if (_tuple.Item2 is null) {
            _tuple.Item2 = item;
            return true;
        }
        if (_tuple.Item2 == item) return false;

        // Item 3
        if (_tuple.Item3 is null) {
            _tuple.Item3 = item;
            return true;
        }
        if (_tuple.Item3 == item) return false;

        _set = new HashSet<T>(ReferenceEqualityComparer<T>.Instance) {
            _tuple.Item1, _tuple.Item2, _tuple.Item3, item
        };
        _tuple = default;
        return true;
    }

    public bool Remove(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Remove(item);

        // Item 1
        if (_tuple.Item1 is null) return false;
        if (_tuple.Item1 == item) {
            _tuple = (_tuple.Item2, _tuple.Item3, default!)!;
            return true;
        }

        // Item 2
        if (_tuple.Item2 is null) return false;
        if (_tuple.Item2 == item) {
            _tuple = (_tuple.Item1, _tuple.Item3, default!)!;
            return true;
        }

        // Item 3
        if (_tuple.Item3 is null) return false;
        if (_tuple.Item3 == item) {
            _tuple = (_tuple.Item1, _tuple.Item2, default!)!;
            return true;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Clear()
    {
        _set = null;
        _tuple = default;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_tuple.Item1 is null) yield break;
            yield return _tuple.Item1;
            if (_tuple.Item2 is null) yield break;
            yield return _tuple.Item2;
            if (_tuple.Item3 is null) yield break;
            yield return _tuple.Item3;
        }
    }

    public readonly void Apply<TState>(TState state, Action<TState, T> action)
    {
        if (HasSet) {
            foreach (var item in _set!)
                action(state, item);
            return;
        }
        if (_tuple.Item1 is null) return;
        action(state, _tuple.Item1);
        if (_tuple.Item2 is null) return;
        action(state, _tuple.Item2);
        if (_tuple.Item3 is null) return;
        action(state, _tuple.Item3);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_tuple.Item1 is null) return;
        aggregator(ref state, _tuple.Item1);
        if (_tuple.Item2 is null) return;
        aggregator(ref state, _tuple.Item2);
        if (_tuple.Item3 is null) return;
        aggregator(ref state, _tuple.Item3);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_tuple.Item1 is null) return state;
        state = aggregator(state, _tuple.Item1);
        if (_tuple.Item2 is null) return state;
        state = aggregator(state, _tuple.Item2);
        if (_tuple.Item3 is null) return state;
        state = aggregator(state, _tuple.Item3);
        return state;
    }

    public readonly void CopyTo(Span<T> target)
    {
        var index = 0;
        if (HasSet) {
            foreach (var item in _set!)
                target[index++] = item;
            return;
        }
        if (_tuple.Item1 is null) return;
        target[index++] = _tuple.Item1;
        if (_tuple.Item2 is null) return;
        target[index++] = _tuple.Item2;
        if (_tuple.Item3 is null) return;
        target[index] = _tuple.Item3;
    }
}

/// <summary>
/// A compact <see cref="IRefHashSetSlim{T}"/> that stores up to 4 reference items inline
/// before falling back to a <see cref="HashSet{T}"/>.
/// </summary>
public struct RefHashSetSlim4<T> : IRefHashSetSlim<T>
    where T : class
{
    private (T?, T?, T?, T?) _tuple;
    private HashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get {
            if (HasSet) return _set!.Count;
            if (_tuple.Item1 is null) return 0;
            if (_tuple.Item2 is null) return 1;
            if (_tuple.Item3 is null) return 2;
            if (_tuple.Item4 is null) return 3;
            return 4;
        }
    }

    public readonly bool Contains(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Contains(item);
        if (_tuple.Item1 == item) return true;
        if (_tuple.Item2 == item) return true;
        if (_tuple.Item3 == item) return true;
        if (_tuple.Item4 == item) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Add(item);

        // Item 1
        if (_tuple.Item1 is null) {
            _tuple.Item1 = item;
            return true;
        }
        if (_tuple.Item1 == item) return false;

        // Item 2
        if (_tuple.Item2 is null) {
            _tuple.Item2 = item;
            return true;
        }
        if (_tuple.Item2 == item) return false;

        // Item 3
        if (_tuple.Item3 is null) {
            _tuple.Item3 = item;
            return true;
        }
        if (_tuple.Item3 == item) return false;

        // Item 4
        if (_tuple.Item4 is null) {
            _tuple.Item4 = item;
            return true;
        }
        if (_tuple.Item4 == item) return false;

        _set = new HashSet<T>(ReferenceEqualityComparer<T>.Instance) {
            _tuple.Item1, _tuple.Item2, _tuple.Item3, _tuple.Item4, item
        };
        _tuple = default;
        return true;
    }

    public bool Remove(T item)
    {
        if (item is null)
            throw new ArgumentNullException(nameof(item));

        if (HasSet) return _set!.Remove(item);

        // Item 1
        if (_tuple.Item1 is null) return false;
        if (_tuple.Item1 == item) {
            _tuple = (_tuple.Item2, _tuple.Item3, _tuple.Item4, default!)!;
            return true;
        }

        // Item 2
        if (_tuple.Item2 is null) return false;
        if (_tuple.Item2 == item) {
            _tuple = (_tuple.Item1, _tuple.Item3, _tuple.Item4, default!)!;
            return true;
        }

        // Item 3
        if (_tuple.Item3 is null) return false;
        if (_tuple.Item3 == item) {
            _tuple = (_tuple.Item1, _tuple.Item2, _tuple.Item4, default!)!;
            return true;
        }

        // Item 4
        if (_tuple.Item4 is null) return false;
        if (_tuple.Item4 == item) {
            _tuple = (_tuple.Item1, _tuple.Item2, _tuple.Item3, default!)!;
            return true;
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Clear()
    {
        _set = null;
        _tuple = default;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_tuple.Item1 is null) yield break;
            yield return _tuple.Item1;
            if (_tuple.Item2 is null) yield break;
            yield return _tuple.Item2;
            if (_tuple.Item3 is null) yield break;
            yield return _tuple.Item3;
            if (_tuple.Item4 is null) yield break;
            yield return _tuple.Item4;
        }
    }

    public readonly void Apply<TState>(TState state, Action<TState, T> action)
    {
        if (HasSet) {
            foreach (var item in _set!)
                action(state, item);
            return;
        }
        if (_tuple.Item1 is null) return;
        action(state, _tuple.Item1);
        if (_tuple.Item2 is null) return;
        action(state, _tuple.Item2);
        if (_tuple.Item3 is null) return;
        action(state, _tuple.Item3);
        if (_tuple.Item4 is null) return;
        action(state, _tuple.Item4);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_tuple.Item1 is null) return;
        aggregator(ref state, _tuple.Item1);
        if (_tuple.Item2 is null) return;
        aggregator(ref state, _tuple.Item2);
        if (_tuple.Item3 is null) return;
        aggregator(ref state, _tuple.Item3);
        if (_tuple.Item4 is null) return;
        aggregator(ref state, _tuple.Item4);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_tuple.Item1 is null) return state;
        state = aggregator(state, _tuple.Item1);
        if (_tuple.Item2 is null) return state;
        state = aggregator(state, _tuple.Item2);
        if (_tuple.Item3 is null) return state;
        state = aggregator(state, _tuple.Item3);
        if (_tuple.Item4 is null) return state;
        state = aggregator(state, _tuple.Item4);
        return state;
    }

    public readonly void CopyTo(Span<T> target)
    {
        var index = 0;
        if (HasSet) {
            foreach (var item in _set!)
                target[index++] = item;
            return;
        }
        if (_tuple.Item1 is null) return;
        target[index++] = _tuple.Item1;
        if (_tuple.Item2 is null) return;
        target[index++] = _tuple.Item2;
        if (_tuple.Item3 is null) return;
        target[index++] = _tuple.Item3;
        if (_tuple.Item4 is null) return;
        target[index] = _tuple.Item4;
    }
}
