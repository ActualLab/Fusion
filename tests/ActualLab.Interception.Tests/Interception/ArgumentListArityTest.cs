using System.Reflection;
using ActualLab.Interception;

namespace ActualLab.Tests.Interception;

public class ArgumentListArityTest
{
    private static readonly CancellationToken CanceledToken = new(true);

    public static TheoryData<int, bool> Arities { get; } = CreateArities();

    // Item types cycle through int, object and CancellationToken, so every arity
    // exercises the struct, class and cancellation token paths of each form.
    [Theory]
    [MemberData(nameof(Arities))]
    public void ArgumentListShouldSupportEveryOperation(int length, bool useGenerics)
    {
        // arrange
        var itemTypes = Enumerable.Range(0, length).Select(GetItemType).ToArray();
        var values = Enumerable.Range(0, length).Select(GetValue).ToArray();
        var type = ArgumentListType.Get(useGenerics, itemTypes);
        var otherFormType = ArgumentListType.Get(!useGenerics, itemTypes);

        // act
        var list = type.Factory.Invoke();
        var defaults = list.ToArray();
        for (var i = 0; i < length; i++) {
            switch (i % 3) {
            case 0:
                list.Set(i, (int)values[i]!);
                break;
            case 1:
                list.SetUntyped(i, values[i]);
                break;
            default:
                list.SetCancellationToken(i, (CancellationToken)values[i]!);
                break;
            }
        }
        var duplicate = list.Duplicate();
        var copy = type.Factory.Invoke();
        copy.SetFrom(list);
        var otherFormCopy = otherFormType.Factory.Invoke();
        otherFormCopy.SetFrom(list);
        var otherFormBackCopy = type.Factory.Invoke();
        otherFormBackCopy.SetFrom(otherFormCopy);
        var reader = new RecordingReader(length);
        list.Read(reader);
        var written = type.Factory.Invoke();
        written.Write(new ArrayWriter(values));

        // assert
        list.Length.Should().Be(length);
        list.Type.Should().BeSameAs(type);
        type.ItemTypes.Should().Equal(itemTypes);
        defaults.Should().Equal(type.DefaultValues);
        list.ToArray().Should().Equal(values);
        list.ToString().Should().Be(otherFormCopy.ToString());
        for (var i = 0; i < length; i++) {
            list.GetType(i).Should().Be(itemTypes[i]);
            list.GetUntyped(i).Should().Be(values[i]);
            list.Get<object>(i).Should().Be(values[i]);
            GetByIndexMethod(list, i).Should().Be(values[i]);
            GetUntypedByIndexMethod(list, i).Should().Be(values[i]);
            list.GetCancellationToken(i).Should().Be(i % 3 == 2 ? CanceledToken : default);
            list.ToArray(i).Should().Equal(values.Where((_, j) => j != i));
        }
        list.GetType(length).Should().BeNull();
        Record.Exception(() => list.Get<object>(length)).Should().BeOfType<ArgumentOutOfRangeException>();
        Record.Exception(() => list.GetUntyped(length)).Should().BeOfType<ArgumentOutOfRangeException>();
        Record.Exception(() => list.Set(length, 0)).Should().BeOfType<ArgumentOutOfRangeException>();
        Record.Exception(() => list.SetUntyped(length, 0)).Should().BeOfType<ArgumentOutOfRangeException>();
        list.GetCancellationToken(length).Should().Be(default(CancellationToken));
        list.SetCancellationToken(length, CanceledToken); // Must be ignored
        list.ToArray().Should().Equal(values);

        var nonDefaultItemTypes = list.GetNonDefaultItemTypes();
        if (length < 2)
            nonDefaultItemTypes.Should().BeNull();
        else
            nonDefaultItemTypes.Should().Equal(itemTypes.Select((_, i) => i % 3 == 1 ? typeof(string) : null));

        duplicate.Should().NotBeSameAs(list);
        duplicate.Equals(list).Should().BeTrue();
        duplicate.GetHashCode().Should().Be(list.GetHashCode());
        copy.Equals(list).Should().BeTrue();
        otherFormCopy.ToArray().Should().Equal(values);
        otherFormBackCopy.Equals(list).Should().BeTrue();
        written.Equals(list).Should().BeTrue();
        reader.Items.Should().Equal(values);
        reader.Kinds.Should().Equal(Enumerable.Range(0, length).Select(i => GetExpectedReadKind(type, i)));

        for (var i = 0; i < length; i++) {
            var changed = list.Duplicate();
            changed.SetUntyped(i, GetOtherValue(i));
            changed.Equals(list).Should().BeFalse();
            changed.Equals(list, i).Should().BeTrue();
            changed.GetHashCode(i).Should().Be(list.GetHashCode(i), "the hash code must ignore the skipped item");
            list.Equals(changed, (i + 1) % length).Should().Be(length == 1);
        }
        list.Equals(otherFormCopy, -1).Should().Be(length == 0);
    }

    // Private methods

    private static TheoryData<int, bool> CreateArities()
    {
        var data = new TheoryData<int, bool>();
        for (var length = 0; length <= ArgumentList.MaxItemCount; length++) {
            data.Add(length, true);
            data.Add(length, false);
        }
        return data;
    }

    private static Type GetItemType(int index)
        => (index % 3) switch {
            0 => typeof(int),
            1 => typeof(object),
            _ => typeof(CancellationToken),
        };

    private static object? GetValue(int index)
        => (index % 3) switch {
            0 => index + 1,
            1 => $"s{index}",
            _ => CanceledToken,
        };

    private static object? GetOtherValue(int index)
        => (index % 3) switch {
            0 => -1,
            1 => "other",
            _ => default(CancellationToken),
        };

    private static string GetExpectedReadKind(ArgumentListType type, int index)
    {
        if (index >= type.GenericItemCount)
            return "any";

        return type.ItemTypes[index].IsValueType ? "struct" : "class";
    }

    private static object? GetByIndexMethod(ArgumentList list, int index)
        => typeof(ArgumentList)
            .GetMethod($"Get{index}", Type.EmptyTypes)!
            .MakeGenericMethod(typeof(object))
            .Invoke(list, null);

    private static object? GetUntypedByIndexMethod(ArgumentList list, int index)
        => typeof(ArgumentList)
            .GetMethod($"Get{index}Untyped", Type.EmptyTypes)!
            .Invoke(list, null);

    // Nested types

    private sealed class RecordingReader(int length) : ArgumentListReader
    {
        public object?[] Items { get; } = new object?[length];
        public string[] Kinds { get; } = new string[length];

        public override void OnStruct<T>(T item, int index)
        {
            Items[index] = item;
            Kinds[index] = "struct";
        }

        public override void OnClass(Type type, object? item, int index)
        {
            Items[index] = item;
            Kinds[index] = "class";
        }

        public override void OnAny(Type type, object? item, int index)
        {
            Items[index] = item;
            Kinds[index] = "any";
        }
    }

    private sealed class ArrayWriter(object?[] values) : ArgumentListWriter
    {
        public override T OnStruct<T>(int index)
            => (T)values[index]!;

        public override object? OnClass(Type type, int index)
            => values[index];

        public override object? OnAny(Type type, int index, object? defaultValue)
            => values[index];
    }
}
