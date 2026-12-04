using System.Diagnostics;
using System.Reflection;
using ActualLab.Reflection;
using G = ActualLab.Tests.Reflection.LazyAccessorTest.Holder<ActualLab.Tests.Reflection.LazyAccessorTest.GetterTag>;
using S = ActualLab.Tests.Reflection.LazyAccessorTest.Holder<ActualLab.Tests.Reflection.LazyAccessorTest.SetterTag>;
using E = ActualLab.Tests.Reflection.LazyAccessorTest.Holder<ActualLab.Tests.Reflection.LazyAccessorTest.EdgeTag>;
using D = ActualLab.Tests.Reflection.LazyAccessorTest.Holder<ActualLab.Tests.Reflection.LazyAccessorTest.DirectTag>;
using T = ActualLab.Tests.Reflection.LazyAccessorTest.Holder<ActualLab.Tests.Reflection.LazyAccessorTest.ThresholdTag>;

namespace ActualLab.Tests.Reflection;

// Shares the collection with ActivatorExtTest, since both replace RuntimeCodegen.OnCreateDelegate.
// Accessors and their delegates are cached per process, so every test uses its own members.
[Collection(nameof(RuntimeCodegen))]
public class LazyAccessorTest(ITestOutputHelper @out) : TestBase(@out)
{
    private const int Threshold = 3;

    [Fact]
    public void GetterTest()
    {
        var h = new G();
        TestGetter<IHolder, string>(nameof(G.StringProperty), false, h, i => h.StringProperty = $"{i}", i => $"{i}");
        TestGetter<object, object>(nameof(G.StringProperty), false, h, i => h.StringProperty = $"{i}", i => $"{i}");
        TestGetter<IHolder, object>(nameof(G.IntProperty), true, h, i => h.IntProperty = i, i => i);
        TestGetter<G, string>(nameof(G.StringField), false, h, i => h.StringField = $"{i}", i => $"{i}");
        TestGetter<G, int>(nameof(G.IntField), false, h, i => h.IntField = i, i => i);
        TestGetter<IHolder, object>(nameof(G.IntField), true, h, i => h.IntField = i, i => i);
        TestGetter<IHolder, int?>(nameof(G.NullableIntProperty), false, h,
            i => h.NullableIntProperty = NullIfZero(i), NullIfZero);
        TestGetter<object, string>(nameof(G.StaticStringProperty), false, null!,
            i => G.StaticStringProperty = $"{i}", i => $"{i}");
        // A static member ignores the source, so its type doesn't have to be related to the declaring type
        TestGetter<string, object>(nameof(G.StaticIntField), true, "x", i => G.StaticIntField = i, i => i);
    }

    [Fact]
    public void SetterTest()
    {
        var h = new S();
        TestSetter<IHolder, string>(nameof(S.StringProperty), false, h, i => $"{i}", () => h.StringProperty);
        TestSetter<IHolder, object>(nameof(S.IntProperty), true, h, i => i, () => h.IntProperty);
        TestSetter<S, string>(nameof(S.StringField), false, h, i => $"{i}", () => h.StringField);
        TestSetter<S, int>(nameof(S.IntField), false, h, i => i, () => h.IntField);
        TestSetter<IHolder, object>(nameof(S.IntField), true, h, i => i, () => h.IntField);
        TestSetter<IHolder, int?>(nameof(S.NullableIntProperty), false, h, NullIfZero, () => h.NullableIntProperty);
        TestSetter<object, object>(nameof(S.NullableIntProperty), true, h,
            i => NullIfZero(i)!, () => h.NullableIntProperty);
        // Contravariant: the value type is more derived than the member type
        TestSetter<IHolder, string>(nameof(S.ObjectProperty), false, h, i => $"{i}", () => h.ObjectProperty);
        TestSetter<object, string>(nameof(S.StaticStringProperty), false, null!,
            i => $"{i}", () => S.StaticStringProperty);
        TestSetter<object, object>(nameof(S.StaticIntField), true, null!, i => i, () => S.StaticIntField);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ThresholdEdgeCaseTest(int threshold)
    {
        // arrange
        var h = new E();
        var getterMember = GetMember(typeof(E), threshold == 0 ? nameof(E.IntProperty) : nameof(E.IntField));
        var setterMember = GetMember(typeof(E), threshold == 0 ? nameof(E.StringField) : nameof(E.StringProperty));
        var getter = getterMember.GetGetter<object, object>(true);
        var setter = setterMember.GetSetter<object, object>(true);

        // act + assert
        RunWithThreshold(threshold, threshold, [getterMember, setterMember], createCount => {
            for (var i = 0; i < threshold; i++) {
                getter.Invoke(h).Should().Be(0);
                setter.Invoke(h, $"{i}");
                createCount().Should().Be(
                    ExpectedCountBeforeThreshold(getterMember) + ExpectedCountBeforeThreshold(setterMember));
            }
            getter.Invoke(h).Should().Be(0);
            setter.Invoke(h, "a");
            createCount().Should().Be(ExpectedCountAfterThreshold * 2);
            getter.Invoke(h).Should().Be(0);
            setter.Invoke(h, "b");
            createCount().Should().Be(ExpectedCountAfterThreshold * 2);
            (threshold == 0 ? h.StringField : h.StringProperty).Should().Be("b");
        });
    }

    [Fact]
    public void FieldAndPropertyThresholdsAreSeparateTest()
    {
        // arrange
        var h = new T();
        var property = GetMember(typeof(T), nameof(T.IntProperty));
        var field = GetMember(typeof(T), nameof(T.IntField));
        var propertyGetter = property.GetGetter<object, object>(true);
        var fieldGetter = field.GetGetter<object, object>(true);

        // act + assert
        RunWithThreshold(2, 4, [property], propertyCount => {
            RunWithThreshold(2, 4, [field], fieldCount => {
                for (var i = 0; i < 5; i++) {
                    propertyGetter.Invoke(h).Should().Be(0);
                    fieldGetter.Invoke(h).Should().Be(0);
                    propertyCount().Should().Be(i >= 2 ? ExpectedCountAfterThreshold : Debugger.IsAttached ? 1 : 0);
                    var fieldThreshold = Environment.Version.Major >= 9 ? 4 : 2;
                    fieldCount().Should().Be(i >= fieldThreshold ? ExpectedCountAfterThreshold : 0);
                }
            });
        });
    }

    [Fact]
    public void DirectAccessorTest()
    {
        // arrange
        var member = GetMember(typeof(D), nameof(D.IntProperty));
        var getter = member.GetGetter<D, int>();
        var setter = member.GetSetter<D, int>();

        // assert: no lazy stage
        getter.LazyFunc.Should().BeSameAs(getter.Func);
        setter.LazyAction.Should().BeSameAs(setter.Action);

        // act
        var d = new D();
        setter.Invoke(d, 3);

        // assert
        getter.Invoke(d).Should().Be(3);
    }

    [Fact]
    public void WrappedDelegateTest()
    {
        // arrange
        Func<L1, int> func = static x => x.IntField;
        Action<L1, int> action = static (x, value) => x.IntField = value;

        // act
        LazyGetter<L1, int> getter = func;
        LazySetter<L1, int> setter = action;

        // assert
        getter.Func.Should().BeSameAs(func);
        getter.LazyFunc.Should().BeSameAs(func);
        getter.Member.Should().BeSameAs(func.Method);
        setter.Action.Should().BeSameAs(action);
        setter.LazyAction.Should().BeSameAs(action);

        // act + assert: invoke
        var l = new L1();
        RunWithThreshold(0, 0, [func.Method], createCount => {
            setter.Invoke(l, 5);
            getter.Invoke(l).Should().Be(5);
            new LazyGetter<L1, int>(func).Invoke(l).Should().Be(5);
            createCount().Should().Be(0);
        });
    }

    [Fact]
    public void LazyFuncTest()
    {
        // arrange
        var member = GetMember(typeof(L1), nameof(L1.StringProperty));
        var getter = member.GetGetter<object, object>(true);
        var setter = member.GetSetter<object, object>(true);

        // act + assert
        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            var lazyFunc = getter.LazyFunc;
            lazyFunc.Target.Should().BeSameAs(getter);
            setter.LazyAction.Target.Should().BeSameAs(setter);
            var h = new L1();
            setter.LazyAction.Invoke(h, "a");
            lazyFunc.Invoke(h).Should().Be("a");
            createCount().Should().Be(Debugger.IsAttached ? 2 : 0);

            // Func generates the delegate right away, and LazyFunc returns it after that
            var func = getter.Func;
            createCount().Should().Be(Debugger.IsAttached ? 2 : 1);
            getter.LazyFunc.Should().BeSameAs(func);
            lazyFunc.Invoke(h).Should().Be("a");
        });
    }

    [Fact]
    public void GetAccessorIsCachedTest()
    {
        var member = GetMember(typeof(L1), nameof(L1.IntField));
        member.GetGetter<L1, int>().Should().BeSameAs(member.GetGetter<L1, int>());
        member.GetGetter<L1, object>(true).Should().BeSameAs(member.GetGetter<L1, object>(true));
        member.GetSetter<L1, int>().Should().BeSameAs(member.GetSetter<L1, int>());
        var stringMember = GetMember(typeof(L1), nameof(L1.StringProperty));
        stringMember.GetGetter<L1, object>(true).Should().NotBeSameAs(stringMember.GetGetter<L1, object>(false));
    }

    [Fact]
    public void TypeMismatchTest()
    {
        var member = GetMember(typeof(L1), nameof(L1.IntField));
        ((Action)(() => member.GetGetter<L1, long>())).Should().Throw<InvalidCastException>();
        ((Action)(() => member.GetGetter<L1, object>())).Should().Throw<InvalidCastException>();
        ((Action)(() => member.GetSetter<L1, long>())).Should().Throw<InvalidCastException>();
        ((Action)(() => member.GetSetter<L1, object>())).Should().Throw<InvalidCastException>();
    }

    [Fact]
    public void UnrelatedSourceTypeTest()
    {
        // The codegen decides on unrelated types on the very first call, not at the threshold
        var member = GetMember(typeof(U1), nameof(U1.IntProperty));
        var getter = member.GetGetter<IUnrelated, int>();
        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            // Reflection would just work with this source, but the delegate may reject the types
            try {
                _ = getter.Invoke(new U2());
            }
            catch {
                // Whatever the delegate does here is fine: the test checks it's the delegate doing it
            }
            createCount().Should().Be(1);
        });
    }

    [Fact]
    public void ExceptionsAreNotWrappedTest()
    {
        // arrange
        var member = GetMember(typeof(X1), nameof(X1.ThrowingProperty));
        var getter = member.GetGetter<object, object>(true);
        var setter = member.GetSetter<object, object>(true);
        var x = new X1();

        // act + assert
        RunWithThreshold(Threshold, Threshold, [member], _ => {
            for (var i = 0; i < Threshold + 2; i++) {
                ((Action)(() => getter.Invoke(x))).Should().Throw<InvalidOperationException>();
                ((Action)(() => setter.Invoke(x, 1))).Should().Throw<InvalidOperationException>();
            }
        });
    }

    [Fact]
    public void ReceiverErrorsMatchDelegateTest()
    {
        // Each case uses a cold accessor, since a call routed to the delegate builds it
        AssertGetterError<R1>(nameof(R1.IntProperty), null, typeof(NullReferenceException));
        AssertGetterError<R2>(nameof(R2.IntProperty), new object(), typeof(InvalidCastException));
        AssertGetterError<R3>(nameof(R3.IntField), null, typeof(NullReferenceException));
        AssertGetterError<R4>(nameof(R4.IntField), new object(), typeof(InvalidCastException));

        static void AssertGetterError<TType>(string memberName, object? source, Type errorType)
        {
            var member = GetMember(typeof(TType), memberName);
            var getter = member.GetGetter<object, object>(true);
            RunWithThreshold(Threshold, Threshold, [member], createCount => {
                ((Action)(() => getter.Invoke(source!))).Should().Throw<Exception>()
                    .Which.GetType().Should().Be(errorType);
                createCount().Should().Be(1);
            });
        }
    }

    [Fact]
    public void SetterValueErrorsMatchDelegateTest()
    {
        // Reflection would widen an int and turn null into 0, but the delegate throws.
        // Each case uses a cold accessor, since a value routed to the delegate builds it.
        AssertSetterError<V1>(1);
        AssertSetterError<V2>(null);
        AssertSetterError<V3>("1");

        var member = GetMember(typeof(V4), nameof(V4.LongField));
        var setter = member.GetSetter<object, object>(true);
        var v = new V4();
        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            setter.Invoke(v, 2L);
            v.LongField.Should().Be(2L);
            createCount().Should().Be(0);
        });

        static void AssertSetterError<TType>(object? value)
            where TType : new()
        {
            var member = GetMember(typeof(TType), nameof(V1.LongField));
            var eagerSetter = member.GetSetter<TType, object>(true).Action;
            var setter = member.GetSetter<object, object>(true);
            var target = new TType();
            var expected = ((Action)(() => eagerSetter.Invoke(target, value!))).Should().Throw<Exception>().Which;
            RunWithThreshold(Threshold, Threshold, [member], createCount => {
                ((Action)(() => setter.Invoke(target, value!))).Should().Throw<Exception>()
                    .Which.GetType().Should().Be(expected.GetType());
                createCount().Should().Be(1);
            });
        }
    }

    [Fact]
    public void TypeMissingIsSetAsValueTest()
    {
        // arrange
        var member = GetMember(typeof(M1), nameof(M1.ObjectProperty));
        var setter = member.GetSetter<object, object>(true);
        var m = new M1();

        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            // act
            setter.Invoke(m, Type.Missing);

            // assert
            m.ObjectProperty.Should().BeSameAs(Type.Missing);
            createCount().Should().Be(1);
        });
    }

    [Fact]
    public void BoxedStructSourceUsesDelegateTest()
    {
        // arrange
        var member = GetMember(typeof(BoxedStruct), nameof(BoxedStruct.IntField));
        var getter = member.GetGetter<object, int>();
        object box = new BoxedStruct { IntField = 3 };

        // act + assert
        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            getter.Invoke(box).Should().Be(3);
            createCount().Should().Be(1);
        });
    }

    [Fact]
    public void ReadonlyAndConstFieldsUseDelegateTest()
    {
        var readonlyField = GetMember(typeof(F1), nameof(F1.ReadonlyIntField));
        var readonlySetter = readonlyField.GetSetter<object, object>(true);
        var f = new F1();
        RunWithThreshold(Threshold, Threshold, [readonlyField], createCount => {
            try {
                readonlySetter.Invoke(f, 5);
            }
            catch {
                // Whatever the delegate does here is fine: the test checks it's the delegate doing it
            }
            createCount().Should().Be(1);
        });

        var staticReadonlyField = GetMember(typeof(F1), nameof(F1.StaticReadonlyIntField));
        var staticReadonlySetter = staticReadonlyField.GetSetter<object, object>(true);
        RunWithThreshold(Threshold, Threshold, [staticReadonlyField], createCount => {
            try {
                staticReadonlySetter.Invoke(null!, 5);
            }
            catch {
                // Same as above
            }
            createCount().Should().Be(1);
        });

        var constField = typeof(F1).GetField(nameof(F1.ConstIntField))!;
        var constGetter = constField.GetGetter<object, object>(true);
        RunWithThreshold(Threshold, Threshold, [constField], createCount => {
            try {
                _ = constGetter.Invoke(null!);
            }
            catch {
                // Same as above
            }
            createCount().Should().Be(1);
        });
    }

    // Private methods

    private static void TestGetter<TSource, TValue>(
        string memberName, bool isValueUntyped, TSource source, Action<int> set, Func<int, TValue> expected)
    {
        var member = GetMember(typeof(G), memberName);
        var getter = member.GetGetter<TSource, TValue>(isValueUntyped);
        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            for (var i = 0; i < Threshold + 3; i++) {
                set(i);
                getter.Invoke(source).Should().Be(expected(i), $"{memberName}, call #{i}");
                if (i == Threshold - 1)
                    createCount().Should().Be(ExpectedCountBeforeThreshold(member), memberName);
                else if (i == Threshold)
                    createCount().Should().Be(ExpectedCountAfterThreshold, memberName);
            }
            createCount().Should().Be(ExpectedCountAfterThreshold, memberName);
        });
    }

    private static void TestSetter<TSource, TValue>(
        string memberName, bool isValueUntyped, TSource source, Func<int, TValue> value, Func<object?> get)
    {
        var member = GetMember(typeof(S), memberName);
        var setter = member.GetSetter<TSource, TValue>(isValueUntyped);
        RunWithThreshold(Threshold, Threshold, [member], createCount => {
            for (var i = 0; i < Threshold + 3; i++) {
                setter.Invoke(source, value(i));
                get().Should().Be(value(i), $"{memberName}, call #{i}");
                if (i == Threshold - 1)
                    createCount().Should().Be(ExpectedCountBeforeThreshold(member), memberName);
                else if (i == Threshold)
                    createCount().Should().Be(ExpectedCountAfterThreshold, memberName);
            }
            createCount().Should().Be(ExpectedCountAfterThreshold, memberName);
        });
    }

    private static void RunWithThreshold(
        int threshold, int fieldThreshold, MemberInfo[] members, Action<Func<int>> action)
    {
        var oldThreshold = MemberInfoExt.AccessorDelegateThreshold;
        var oldFieldThreshold = MemberInfoExt.FieldAccessorDelegateThreshold;
        var oldOnCreateDelegate = RuntimeCodegen.OnCreateDelegate;
        var created = new ConcurrentBag<MemberInfo>();
        MemberInfoExt.AccessorDelegateThreshold = threshold;
        MemberInfoExt.FieldAccessorDelegateThreshold = fieldThreshold;
        RuntimeCodegen.OnCreateDelegate = (m, _) => {
            if (members.Contains(m))
                created.Add(m);
            oldOnCreateDelegate?.Invoke(m, []);
        };
        try {
            action.Invoke(() => created.Count);
        }
        finally {
            MemberInfoExt.AccessorDelegateThreshold = oldThreshold;
            MemberInfoExt.FieldAccessorDelegateThreshold = oldFieldThreshold;
            RuntimeCodegen.OnCreateDelegate = oldOnCreateDelegate;
        }
    }

    private static MemberInfo GetMember(Type type, string name)
        => (MemberInfo?)type.GetProperty(name) ?? type.GetField(name)!;

    private static int? NullIfZero(int value)
        => value == 0 ? null : value;

    // With a debugger attached, properties skip reflection, since a new MethodInvoker emits there
    private static int ExpectedCountBeforeThreshold(MemberInfo member)
        => Debugger.IsAttached && member is PropertyInfo ? 1 : 0;

    private static int ExpectedCountAfterThreshold
        => MustCreateDelegates || Debugger.IsAttached ? 1 : 0;

    private static bool MustCreateDelegates
#if NET8_0_OR_GREATER
        => RuntimeCodegen.Mode != RuntimeCodegenMode.InterpretedExpressions;
#else
        => true;
#endif

    // Nested types

    public interface IHolder;
    public interface IUnrelated;

    public class Holder<TTag> : IHolder
    {
        public static string StaticStringProperty { get; set; } = "";
        public static int StaticIntField;

        public string StringField = "";
        public int IntField;
        public string StringProperty { get; set; } = "";
        public int IntProperty { get; set; }
        public int? NullableIntProperty { get; set; }
        public object? ObjectProperty { get; set; }
    }

    public sealed class GetterTag;
    public sealed class SetterTag;
    public sealed class EdgeTag;
    public sealed class DirectTag;
    public sealed class ThresholdTag;

    public class L1
    {
        public int IntField;
        public string StringProperty { get; set; } = "";
    }

    public class U1
    {
        public int IntProperty { get; set; }
    }

    public class U2 : U1, IUnrelated;

    public class X1
    {
        public int ThrowingProperty {
            get => throw new InvalidOperationException("Getter failed.");
            set => throw new InvalidOperationException("Setter failed.");
        }
    }

    public class R1 { public int IntProperty { get; set; } }
    public class R2 { public int IntProperty { get; set; } }
    public class R3 { public int IntField; }
    public class R4 { public int IntField; }

    public class V1 { public long LongField; }
    public class V2 { public long LongField; }
    public class V3 { public long LongField; }
    public class V4 { public long LongField; }

    public class M1
    {
        public object? ObjectProperty { get; set; }
    }

    public struct BoxedStruct
    {
        public int IntField;
    }

    public class F1
    {
        public const int ConstIntField = 1;
        public static readonly int StaticReadonlyIntField = 1;

        public readonly int ReadonlyIntField = 1;
    }
}
