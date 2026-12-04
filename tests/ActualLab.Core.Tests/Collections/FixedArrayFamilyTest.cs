using System.Globalization;
using System.Reflection;
using ActualLab.Collections.Fixed;

namespace ActualLab.Tests.Collections;

public class FixedArrayFamilyTest
{
    private delegate ReadOnlySpan<int> ReadOnlySpanGetter<TArray>(ref TArray array);
    private delegate Span<int> SpanGetter<TArray>(ref TArray array);

    private static readonly int[] SizeList =
        typeof(FixedArray0<>).Assembly.GetTypes()
            .Where(t => t.IsGenericTypeDefinition && t.Namespace == typeof(FixedArray0<>).Namespace)
            .Select(t => t.Name.Split('`')[0])
            .Where(n => n.StartsWith("FixedArray", StringComparison.Ordinal))
            .Select(n => int.Parse(n["FixedArray".Length..], CultureInfo.InvariantCulture))
            .Where(n => n > 0)
            .OrderBy(n => n)
            .ToArray();

    public static TheoryData<int> Sizes { get; } = new(SizeList);

    [Fact]
    public void FamilyShouldCoverSizesOneToSixteen()
    {
        // act
        var sizes = SizeList;

        // assert
        sizes.Should().Equal(Enumerable.Range(1, 16));
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void FixedArrayShouldExposeItemsSpanAndEquality(int size)
    {
        // arrange
        var arrayType = typeof(FixedArray0<>).Assembly
            .GetType($"{typeof(FixedArray0<>).Namespace}.FixedArray{size}`1", throwOnError: true)!
            .MakeGenericType(typeof(int));
        var probe = typeof(FixedArrayFamilyTest)
            .GetMethod(nameof(Probe), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(arrayType);
        var items = Enumerable.Range(1, size).ToArray();

        // act
        var result = (ProbeResult)probe.Invoke(null, [items])!;

        // assert
        result.ItemValues.Should().Equal(items.Cast<object>());
        result.ReadOnlySpanItems.Should().Equal(items);
        result.SpanLength.Should().Be(size);
        result.EmptyItems.Should().HaveCount(size).And.OnlyContain(x => x == 0);
        result.EqualsSameItems.Should().BeTrue();
        result.EqualsSameItemsAsObject.Should().BeTrue();
        result.HasSameHashCode.Should().BeTrue();
        result.EqualsOtherItems.Should().BeFalse();
        result.EqualsEmpty.Should().BeFalse();
        result.EqualityOperatorResult.Should().BeTrue();
        result.InequalityOperatorResult.Should().BeTrue();
    }

    // Private methods

    // Generic so that Span / ReadOnlySpan getters can be bound to typed delegates
    private static ProbeResult Probe<TArray>(int[] items)
        where TArray : struct, IEquatable<TArray>
    {
        var type = typeof(TArray);
        var otherItems = items.ToArray();
        otherItems[^1] = -1;
        var readOnlySpanGetter = (ReadOnlySpanGetter<TArray>)Delegate.CreateDelegate(
            typeof(ReadOnlySpanGetter<TArray>), type.GetProperty("ReadOnlySpan")!.GetMethod!);
        var spanGetter = (SpanGetter<TArray>)Delegate.CreateDelegate(
            typeof(SpanGetter<TArray>), type.GetProperty("Span")!.GetMethod!);

        var a = (TArray)Activator.CreateInstance(type, [items.ToArray()])!;
        var b = (TArray)Activator.CreateInstance(type, [items.ToArray()])!;
        var c = (TArray)Activator.CreateInstance(type, [otherItems])!;
        var empty = (TArray)type.GetMethod("New", Type.EmptyTypes)!.Invoke(null, null)!;
        var itemValues = Enumerable.Range(0, items.Length)
            .Select(i => type.GetProperty($"Item{i}")!.GetValue(a))
            .ToList();
        return new ProbeResult(
            itemValues,
            readOnlySpanGetter(ref a).ToArray(),
            spanGetter(ref a).Length,
            readOnlySpanGetter(ref empty).ToArray(),
            a.Equals(b),
            a.Equals((object)b),
            a.GetHashCode() == b.GetHashCode(),
            a.Equals(c),
            a.Equals(empty),
            InvokeOperator("op_Equality", a, b),
            InvokeOperator("op_Inequality", a, c));

        bool InvokeOperator(string name, TArray left, TArray right)
            => (bool)type.GetMethod(name)!.Invoke(null, [left, right])!;
    }

    // Nested types

    private sealed record ProbeResult(
        List<object?> ItemValues,
        int[] ReadOnlySpanItems,
        int SpanLength,
        int[] EmptyItems,
        bool EqualsSameItems,
        bool EqualsSameItemsAsObject,
        bool HasSameHashCode,
        bool EqualsOtherItems,
        bool EqualsEmpty,
        bool EqualityOperatorResult,
        bool InequalityOperatorResult);
}
