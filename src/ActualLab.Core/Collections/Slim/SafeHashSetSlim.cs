namespace ActualLab.Collections.Slim;

/// <summary>
/// A thread-safe compact <see cref="IHashSetSlim{T}"/> that stores up to 1 item inline
/// before falling back to an <see cref="ImmutableHashSet{T}"/>.
/// </summary>
public struct SafeHashSetSlim1<T> : IHashSetSlim<T>
    where T : notnull
{
    private int _count;
    private T _item;
    private ImmutableHashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        get {
            if (HasSet) return _set!.Count;
            return _count;
        }
    }

    public readonly bool Contains(T item)
    {
        if (HasSet) return _set!.Contains(item);
        if (_count >= 1 && EqualityComparer<T>.Default.Equals(_item, item)) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (HasSet) {
            var set = _set!.Add(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) {
            _item = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_item, item))
            return false;

        _set = ImmutableHashSet<T>.Empty
            .Add(_item)
            .Add(item);
        _item = default!;
        return true;
    }

    public bool Remove(T item)
    {
        if (HasSet) {
            var set = _set!.Remove(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) return false;
        if (EqualityComparer<T>.Default.Equals(_item, item)) {
            _item = default!;
            _count--;
            return true;
        }

        return false;
    }

    public void Clear()
    {
        _set = null;
        _item = default!;
        _count = 0;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_count < 1) yield break;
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
        if (_count < 1) return;
        action(state, _item);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_count < 1) return;
        aggregator(ref state, _item);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_count < 1) return state;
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
        if (_count < 1) return;
        target[index] = _item;
    }
}

/// <summary>
/// A thread-safe compact <see cref="IHashSetSlim{T}"/> that stores up to 2 items inline
/// before falling back to an <see cref="ImmutableHashSet{T}"/>.
/// </summary>
public struct SafeHashSetSlim2<T> : IHashSetSlim<T>
    where T : notnull
{
    private int _count;
    private (T, T) _tuple;
    private ImmutableHashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        get {
            if (HasSet) return _set!.Count;
            return _count;
        }
    }

    public readonly bool Contains(T item)
    {
        if (HasSet) return _set!.Contains(item);
        if (_count >= 1 && EqualityComparer<T>.Default.Equals(_tuple.Item1, item)) return true;
        if (_count >= 2 && EqualityComparer<T>.Default.Equals(_tuple.Item2, item)) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (HasSet) {
            var set = _set!.Add(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) {
            _tuple.Item1 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item1, item))
            return false;

        // Item 2
        if (_count < 2) {
            _tuple.Item2 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item2, item))
            return false;

        _set = ImmutableHashSet<T>.Empty
            .Add(_tuple.Item1)
            .Add(_tuple.Item2)
            .Add(item);
        _tuple = default;
        return true;
    }

    public bool Remove(T item)
    {
        if (HasSet) {
            var set = _set!.Remove(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item1, item)) {
            _tuple = (_tuple.Item2, default)!;
            _count--;
            return true;
        }

        // Item 2
        if (_count < 2) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item2, item)) {
            _tuple = (_tuple.Item1, default)!;
            _count--;
            return true;
        }

        return false;
    }

    public void Clear()
    {
        _set = null;
        _tuple = default;
        _count = 0;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_count < 1) yield break;
            yield return _tuple.Item1;
            if (_count < 2) yield break;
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
        if (_count < 1) return;
        action(state, _tuple.Item1);
        if (_count < 2) return;
        action(state, _tuple.Item2);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_count < 1) return;
        aggregator(ref state, _tuple.Item1);
        if (_count < 2) return;
        aggregator(ref state, _tuple.Item2);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_count < 1) return state;
        state = aggregator(state, _tuple.Item1);
        if (_count < 2) return state;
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
        if (_count < 1) return;
        target[index++] = _tuple.Item1;
        if (_count < 2) return;
        target[index] = _tuple.Item2;
    }
}

/// <summary>
/// A thread-safe compact <see cref="IHashSetSlim{T}"/> that stores up to 3 items inline
/// before falling back to an <see cref="ImmutableHashSet{T}"/>.
/// </summary>
public struct SafeHashSetSlim3<T> : IHashSetSlim<T>
    where T : notnull
{
    private int _count;
    private (T, T, T) _tuple;
    private ImmutableHashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        get {
            if (HasSet) return _set!.Count;
            return _count;
        }
    }

    public readonly bool Contains(T item)
    {
        if (HasSet) return _set!.Contains(item);
        if (_count >= 1 && EqualityComparer<T>.Default.Equals(_tuple.Item1, item)) return true;
        if (_count >= 2 && EqualityComparer<T>.Default.Equals(_tuple.Item2, item)) return true;
        if (_count >= 3 && EqualityComparer<T>.Default.Equals(_tuple.Item3, item)) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (HasSet) {
            var set = _set!.Add(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) {
            _tuple.Item1 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item1, item))
            return false;

        // Item 2
        if (_count < 2) {
            _tuple.Item2 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item2, item))
            return false;

        // Item 3
        if (_count < 3) {
            _tuple.Item3 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item3, item))
            return false;

        _set = ImmutableHashSet<T>.Empty
            .Add(_tuple.Item1)
            .Add(_tuple.Item2)
            .Add(_tuple.Item3)
            .Add(item);
        _tuple = default;
        return true;
    }

    public bool Remove(T item)
    {
        if (HasSet) {
            var set = _set!.Remove(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item1, item)) {
            _tuple = (_tuple.Item2, _tuple.Item3, default)!;
            _count--;
            return true;
        }

        // Item 2
        if (_count < 2) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item2, item)) {
            _tuple = (_tuple.Item1, _tuple.Item3, default)!;
            _count--;
            return true;
        }

        // Item 3
        if (_count < 3) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item3, item)) {
            _tuple = (_tuple.Item1, _tuple.Item2, default)!;
            _count--;
            return true;
        }

        return false;
    }

    public void Clear()
    {
        _set = null;
        _tuple = default;
        _count = 0;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_count < 1) yield break;
            yield return _tuple.Item1;
            if (_count < 2) yield break;
            yield return _tuple.Item2;
            if (_count < 3) yield break;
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
        if (_count < 1) return;
        action(state, _tuple.Item1);
        if (_count < 2) return;
        action(state, _tuple.Item2);
        if (_count < 3) return;
        action(state, _tuple.Item3);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_count < 1) return;
        aggregator(ref state, _tuple.Item1);
        if (_count < 2) return;
        aggregator(ref state, _tuple.Item2);
        if (_count < 3) return;
        aggregator(ref state, _tuple.Item3);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_count < 1) return state;
        state = aggregator(state, _tuple.Item1);
        if (_count < 2) return state;
        state = aggregator(state, _tuple.Item2);
        if (_count < 3) return state;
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
        if (_count < 1) return;
        target[index++] = _tuple.Item1;
        if (_count < 2) return;
        target[index++] = _tuple.Item2;
        if (_count < 3) return;
        target[index] = _tuple.Item3;
    }
}

/// <summary>
/// A thread-safe compact <see cref="IHashSetSlim{T}"/> that stores up to 4 items inline
/// before falling back to an <see cref="ImmutableHashSet{T}"/>.
/// </summary>
public struct SafeHashSetSlim4<T> : IHashSetSlim<T>
    where T : notnull
{
    private int _count;
    private (T, T, T, T) _tuple;
    private ImmutableHashSet<T>? _set;

    private readonly bool HasSet {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _set is not null;
    }

    public readonly int Count {
        get {
            if (HasSet) return _set!.Count;
            return _count;
        }
    }

    public readonly bool Contains(T item)
    {
        if (HasSet) return _set!.Contains(item);
        if (_count >= 1 && EqualityComparer<T>.Default.Equals(_tuple.Item1, item)) return true;
        if (_count >= 2 && EqualityComparer<T>.Default.Equals(_tuple.Item2, item)) return true;
        if (_count >= 3 && EqualityComparer<T>.Default.Equals(_tuple.Item3, item)) return true;
        if (_count >= 4 && EqualityComparer<T>.Default.Equals(_tuple.Item4, item)) return true;
        return false;
    }

    public bool Add(T item)
    {
        if (HasSet) {
            var set = _set!.Add(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) {
            _tuple.Item1 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item1, item))
            return false;

        // Item 2
        if (_count < 2) {
            _tuple.Item2 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item2, item))
            return false;

        // Item 3
        if (_count < 3) {
            _tuple.Item3 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item3, item))
            return false;

        // Item 4
        if (_count < 4) {
            _tuple.Item4 = item;
            _count++;
            return true;
        }
        if (EqualityComparer<T>.Default.Equals(_tuple.Item4, item))
            return false;

        _set = ImmutableHashSet<T>.Empty
            .Add(_tuple.Item1)
            .Add(_tuple.Item2)
            .Add(_tuple.Item3)
            .Add(_tuple.Item4)
            .Add(item);
        _tuple = default;
        return true;
    }

    public bool Remove(T item)
    {
        if (HasSet) {
            var set = _set!.Remove(item);
            if (set == _set) return false;
            _set = set;
            return true;
        }

        // Item 1
        if (_count < 1) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item1, item)) {
            _tuple = (_tuple.Item2, _tuple.Item3, _tuple.Item4, default)!;
            _count--;
            return true;
        }

        // Item 2
        if (_count < 2) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item2, item)) {
            _tuple = (_tuple.Item1, _tuple.Item3, _tuple.Item4, default)!;
            _count--;
            return true;
        }

        // Item 3
        if (_count < 3) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item3, item)) {
            _tuple = (_tuple.Item1, _tuple.Item2, _tuple.Item4, default)!;
            _count--;
            return true;
        }

        // Item 4
        if (_count < 4) return false;
        if (EqualityComparer<T>.Default.Equals(_tuple.Item4, item)) {
            _tuple = (_tuple.Item1, _tuple.Item2, _tuple.Item3, default)!;
            _count--;
            return true;
        }

        return false;
    }

    public void Clear()
    {
        _set = null;
        _tuple = default;
        _count = 0;
    }

    public readonly IEnumerable<T> Items {
        get {
            if (HasSet) {
                foreach (var item in _set!)
                    yield return item;
                yield break;
            }
            if (_count < 1) yield break;
            yield return _tuple.Item1;
            if (_count < 2) yield break;
            yield return _tuple.Item2;
            if (_count < 3) yield break;
            yield return _tuple.Item3;
            if (_count < 4) yield break;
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
        if (_count < 1) return;
        action(state, _tuple.Item1);
        if (_count < 2) return;
        action(state, _tuple.Item2);
        if (_count < 3) return;
        action(state, _tuple.Item3);
        if (_count < 4) return;
        action(state, _tuple.Item4);
    }

    public readonly void Aggregate<TState>(ref TState state, Aggregator<TState, T> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                aggregator(ref state, item);
            return;
        }
        if (_count < 1) return;
        aggregator(ref state, _tuple.Item1);
        if (_count < 2) return;
        aggregator(ref state, _tuple.Item2);
        if (_count < 3) return;
        aggregator(ref state, _tuple.Item3);
        if (_count < 4) return;
        aggregator(ref state, _tuple.Item4);
    }

    public readonly TState Aggregate<TState>(TState state, Func<TState, T, TState> aggregator)
    {
        if (HasSet) {
            foreach (var item in _set!)
                state = aggregator(state, item);
            return state;
        }
        if (_count < 1) return state;
        state = aggregator(state, _tuple.Item1);
        if (_count < 2) return state;
        state = aggregator(state, _tuple.Item2);
        if (_count < 3) return state;
        state = aggregator(state, _tuple.Item3);
        if (_count < 4) return state;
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
        if (_count < 1) return;
        target[index++] = _tuple.Item1;
        if (_count < 2) return;
        target[index++] = _tuple.Item2;
        if (_count < 3) return;
        target[index++] = _tuple.Item3;
        if (_count < 4) return;
        target[index] = _tuple.Item4;
    }
}
