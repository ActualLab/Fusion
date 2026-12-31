namespace ActualLab.Tests.Collections;

public class ArrayBufferTest
{
    private readonly Random _rnd = new();

    [Fact]
    public void CombinedTest()
    {
        for (var iteration = 0; iteration < 10; iteration++) {
            for (var length = 0; length < 50; length++) {
                var list = new List<byte>(length);
                for (var i = 0; i < length; i++) {
                    list.Add((byte)(_rnd.Next() % 256));
                    Test(list);
                }
            }
        }
    }

    private void Test<T>(List<T> list)
    {
        var buffer = ArrayBuffer<T>.Lease(true);
        try {
            foreach (var i in list)
                buffer.Add(i);
            buffer.ToArray().Should().Equal(list);
            buffer.ToList().Should().Equal(list);

            for (var _ = 0; _ < 5; _++) {
                if (buffer.Count == 0)
                    break;

                var idx = _rnd.Next(list.Count);
                var item = buffer[idx];
                buffer.RemoveAt(idx);
                list.RemoveAt(idx);
                buffer.ToArray().Should().Equal(list);

                idx = _rnd.Next(list.Count);
                buffer.Insert(idx, item);
                list.Insert(idx, item);
                buffer.ToArray().Should().Equal(list);

                idx = _rnd.Next(list.Count);
                var tmp = buffer[idx];
                buffer.SetItem(idx, list[idx]);
                list[idx] = tmp;
                buffer.ToArray().Should().Equal(list);
            }
        }
        finally {
            buffer.Release();
        }
    }

    [Fact]
    public void TestEnsureCapacity1()
    {
        // arrange
        var minCapacity = ArrayBuffer<int>.MinCapacity;
        var b = ArrayBuffer<int>.Lease(true);
        try {
            // act + assert: AddSpan
            for (var i = 0; i < 3; i++) {
                var capacity = b.Capacity;
                capacity.Should().BeGreaterThanOrEqualTo(minCapacity);
                var numbers = Enumerable.Range(0, capacity + 1).ToArray();
                b.AddSpan(numbers.AsSpan());
                b.Capacity.Should().BeGreaterThanOrEqualTo(capacity << 1);
            }

            // act + assert: Clear
            b.Clear();
            b.Capacity.Should().BeGreaterThanOrEqualTo(minCapacity);

            // Same test, but with .AddRange(IEnumerable<T>)
            for (var i = 0; i < 3; i++) {
                var capacity = b.Capacity;
                capacity.Should().BeGreaterThanOrEqualTo(minCapacity);
                var numbers = Enumerable.Range(0, capacity + 1);
                b.AddRange(numbers);
                b.Capacity.Should().BeGreaterThanOrEqualTo(capacity << 1);
            }
        }
        finally {
            b.Release();
        }
    }

    [Fact]
    public void TestEnsureCapacity2()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => {
            var b = ArrayBuffer<int>.Lease(true);
            try {
                b.EnsureCapacity(int.MaxValue);
            }
            finally {
                b.Release();
            }
        });
    }

    [Fact]
    public void EnsureCapacityShouldKeepBufferWhenItFits()
    {
        // arrange
        var b = ArrayBuffer<int>.Lease(true, 16);
        try {
            b.Add(1);
            var buffer = b.Buffer;

            // act
            b.EnsureCapacity(b.Capacity);

            // assert
            b.Buffer.Should().BeSameAs(buffer);
            b.ToArray().Should().Equal(1);
        }
        finally {
            b.Release();
        }
    }
}
