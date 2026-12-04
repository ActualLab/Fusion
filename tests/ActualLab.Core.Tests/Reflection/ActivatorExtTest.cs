using System.Diagnostics;
using ActualLab.Reflection;

namespace ActualLab.Tests.Reflection;

[Collection(nameof(RuntimeCodegen))]
public class ActivatorExtTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Fact]
    public void CreateInstanceTest()
    {
        typeof(R0).CreateInstance()
            .Should().BeOfType<R0>();
        typeof(R1).CreateInstance(1)
            .Should().BeOfType<R1>();
        typeof(R2).CreateInstance(1, false)
            .Should().BeOfType<R2>();
        typeof(R3).CreateInstance(1, false, default(Unit))
            .Should().BeOfType<R3>();
        typeof(R4).CreateInstance(1, false, default(Unit), "1")
            .Should().BeOfType<R4>();
        typeof(R5).CreateInstance(1, false, default(Unit), "1", 1.0d)
            .Should().BeOfType<R5>();
    }

    [Fact]
    public void CreateInstanceOfValueTypeTest()
    {
        // The constructor delegate returns the declaring type, and CreateInstance casts it to
        // Func<..., object> - delegate return types are covariant only for reference types, so a
        // struct has to be boxed inside the delegate rather than by the cast.
        typeof(S0).CreateInstance().Should().Be(new S0());
        typeof(S1).CreateInstance(1).Should().Be(new S1(1));
        typeof(S2).CreateInstance(1, false).Should().Be(new S2(1, false));
        typeof(S3).CreateInstance(1, false, default(Unit)).Should().Be(new S3(1, false, default));
        typeof(S4).CreateInstance(1, false, default(Unit), "1").Should().Be(new S4(1, false, default, "1"));
        typeof(S5).CreateInstance(1, false, default(Unit), "1", 1.0d)
            .Should().Be(new S5(1, false, default, "1", 1.0d));
    }

    [Fact]
    public void RegisterConstructorDelegateTest()
    {
        // arrange
        Func<P0> f0 = static () => new P0();
        Func<int, P1> f1 = static a => new P1(a);
        Func<int, bool, P2> f2 = static (a, b) => new P2(a, b);
        Func<int, bool, Unit, P3> f3 = static (a, b, c) => new P3(a, b, c);
        Func<int, bool, Unit, string, P4> f4 = static (a, b, c, d) => new P4(a, b, c, d);
        Func<int, bool, Unit, string, double, P5> f5 = static (a, b, c, d, e) => new P5(a, b, c, d, e);
        ActivatorExt.RegisterConstructorDelegate(f0);
        ActivatorExt.RegisterConstructorDelegate(f1);
        ActivatorExt.RegisterConstructorDelegate(f2);
        ActivatorExt.RegisterConstructorDelegate(f3);
        ActivatorExt.RegisterConstructorDelegate(f4);
        ActivatorExt.RegisterConstructorDelegate(f5);

        // act & assert - BeSameAs proves the registered delegate is used instead of codegen
        typeof(P0).GetConstructorDelegate().Should().BeSameAs(f0);
        typeof(P1).GetConstructorDelegate(typeof(int)).Should().BeSameAs(f1);
        typeof(P2).GetConstructorDelegate(typeof(int), typeof(bool)).Should().BeSameAs(f2);
        typeof(P3).GetConstructorDelegate(typeof(int), typeof(bool), typeof(Unit)).Should().BeSameAs(f3);
        typeof(P4).GetConstructorDelegate(typeof(int), typeof(bool), typeof(Unit), typeof(string))
            .Should().BeSameAs(f4);
        typeof(P5).GetConstructorDelegate(typeof(int), typeof(bool), typeof(Unit), typeof(string), typeof(double))
            .Should().BeSameAs(f5);

        typeof(P0).CreateInstance().Should().Be(new P0());
        typeof(P1).CreateInstance(1).Should().Be(new P1(1));
        typeof(P2).CreateInstance(1, false).Should().Be(new P2(1, false));
        typeof(P3).CreateInstance(1, false, default(Unit)).Should().Be(new P3(1, false, default));
        typeof(P4).CreateInstance(1, false, default(Unit), "1").Should().Be(new P4(1, false, default, "1"));
        typeof(P5).CreateInstance(1, false, default(Unit), "1", 1.0d)
            .Should().Be(new P5(1, false, default, "1", 1.0d));
    }

    [Fact]
    public void RegisteredConstructorDelegateIsCovariantTest()
    {
        // Registration must use the constructor's exact declaring type, because callers such as
        // RpcInboundCall.GetFactory cast the cached delegate to a Func returning a base type.
        // arrange
        Func<int, PDerived> factory = static a => new PDerived(a);
        ActivatorExt.RegisterConstructorDelegate(factory);

        // act
        var baseFactory = (Func<int, PBase>)typeof(PDerived).GetConstructorDelegate(typeof(int))!;

        // assert
        baseFactory.Invoke(1).Should().Be(new PDerived(1));
    }

    [Fact]
    public void OnCreateDelegateFiresOnCodegenTest()
    {
        // arrange
        var created = new ConcurrentBag<Type>();
        var oldOnCreateDelegate = RuntimeCodegen.OnCreateDelegate;
        RuntimeCodegen.OnCreateDelegate = (member, _) => created.Add(member.DeclaringType!);
        try {
            // act
            typeof(H1).GetConstructorDelegate(typeof(int));
            ActivatorExt.RegisterConstructorDelegate(static (int a) => new H2(a));
            typeof(H2).GetConstructorDelegate(typeof(int));
        }
        finally {
            RuntimeCodegen.OnCreateDelegate = oldOnCreateDelegate;
        }

        // assert
        created.Should().Contain(typeof(H1));
        created.Should().NotContain(typeof(H2));
    }

    [Fact]
    public void CreateInstanceUsesRegisteredDelegateTest()
    {
        // arrange
        var instance = new Registered();
        ActivatorExt.RegisterConstructorDelegate(() => instance);

        // act
        var result = typeof(Registered).CreateInstance();

        // assert
        result.Should().BeSameAs(instance);
    }

    [Fact]
    public void CreateInstanceDoesNotWrapConstructorExceptionsTest()
    {
        // act
        var act = () => typeof(ThrowingCtor).CreateInstance();

        // assert
        act.Should().Throw<InvalidOperationException>().WithMessage("Constructor failed.");
    }

    [Fact]
    public void CreateInstanceShouldCreateDelegateOnlyAfterThreshold()
    {
        // arrange
        var threshold = ActivatorExt.ConstructorDelegateThreshold;
        var created = new ConcurrentBag<Type>();
        var oldOnCreateDelegate = RuntimeCodegen.OnCreateDelegate;
        RuntimeCodegen.OnCreateDelegate = (member, _) => created.Add(member.DeclaringType!);
        int CreateCount() => created.Count(t => t == typeof(T1));
        try {
            // act & assert
            for (var i = 0; i < threshold; i++)
                typeof(T1).CreateInstance(i).Should().Be(new T1(i));
            CreateCount().Should().Be(Debugger.IsAttached ? 1 : 0);

            typeof(T1).CreateInstance(-1).Should().Be(new T1(-1));
            typeof(T1).CreateInstance(-2).Should().Be(new T1(-2));
            var expectedCount = MustCreateDelegates || Debugger.IsAttached ? 1 : 0;
            CreateCount().Should().Be(expectedCount);
        }
        finally {
            RuntimeCodegen.OnCreateDelegate = oldOnCreateDelegate;
        }
    }

    [Fact]
    public void GetConstructorDelegateShouldCreateDelegateImmediately()
    {
        // act
        typeof(T2).CreateInstance(1);
        var f1 = typeof(T2).GetConstructorDelegate(typeof(int));
        var f2 = typeof(T2).GetConstructorDelegate(typeof(int));

        // assert
        f1.Should().BeOfType<Func<int, T2>>().Which.Invoke(1).Should().Be(new T2(1));
        f2.Should().BeSameAs(f1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void RegisterConstructorDelegateShouldWinAfterPriorCalls(int callCount)
    {
        // arrange
        var type = callCount == 1 ? typeof(L1) : typeof(L2);
        for (var i = 0; i < callCount; i++)
            type.CreateInstance(i).GetType().Should().Be(type);
        object registered = callCount == 1 ? new L1(-1) : new L2(-1);

        // act
        if (registered is L1 l1)
            ActivatorExt.RegisterConstructorDelegate((int _) => l1);
        else
            ActivatorExt.RegisterConstructorDelegate((int _) => (L2)registered);

        // assert
        type.CreateInstance(1).Should().BeSameAs(registered);
    }

    [Fact]
    public void CreateInstanceShouldNotWrapExceptionsOnAnyCall()
    {
        for (var i = 0; i < ActivatorExt.ConstructorDelegateThreshold + 5; i++) {
            // act
            var act = () => typeof(ThrowingCtor1).CreateInstance(i);

            // assert
            act.Should().Throw<InvalidOperationException>()
                .Which.StackTrace.Should().Contain(nameof(ThrowingCtor1));
        }
    }

    [Fact]
    public void CreateInstanceShouldConvertArgumentsOnAnyCall()
    {
        for (var i = 0; i < ActivatorExt.ConstructorDelegateThreshold + 5; i++) {
            // act & assert
            ((C<object>)typeof(C<object>).CreateInstance("s")).Value.Should().Be("s");
            ((C<object>)typeof(C<object>).CreateInstance(i)).Value.Should().Be(i);
            ((C<object>)typeof(C<object>).CreateInstance((int?)null)).Value.Should().BeNull();
            ((C<object>)typeof(C<object>).CreateInstance((int?)i)).Value.Should().Be(i);
            ((C<string>)typeof(C<string>).CreateInstance((string)null!)).Value.Should().BeNull();
            ((C<int?>)typeof(C<int?>).CreateInstance((int?)null)).Value.Should().BeNull();
            ((C<int?>)typeof(C<int?>).CreateInstance((int?)i)).Value.Should().Be(i);
            ((C<DayOfWeek>)typeof(C<DayOfWeek>).CreateInstance(DayOfWeek.Friday)).Value.Should().Be(DayOfWeek.Friday);
            ((C<IReadOnlyList<int>>)typeof(C<IReadOnlyList<int>>).CreateInstance(new[] { i })).Value.Should().Equal(i);
            ((C<(string, int)>)typeof(C<(string, int)>).CreateInstance(("s", i))).Value.Should().Be(("s", i));
            ((S1)typeof(S1).CreateInstance(i)).A.Should().Be(i);
        }
    }

    [Fact]
    public void CreateInstanceShouldBehaveTheSameOnEveryCallWhenArgumentNeedsWidening()
    {
        // GetConstructor(int) finds .ctor(long), which reflection can call and the dynamic method can't

        // act
        var outcomes = Enumerable.Range(0, ActivatorExt.ConstructorDelegateThreshold + 5)
            .Select(i => {
                try {
                    return typeof(C<long>).CreateInstance(i).GetType();
                }
                catch (Exception e) {
                    return e.GetType();
                }
            })
            .Distinct();

        // assert
        outcomes.Should().ContainSingle();
    }

    [Fact]
    public void TypeMissingShouldBeHandledTheSameOnEveryCall()
    {
        // act
        var outcomes = Enumerable.Range(0, ActivatorExt.ConstructorDelegateThreshold + 5)
            .Select(_ => {
                try {
                    return ((C<object>)typeof(C<object>).CreateInstance(Type.Missing)).Value;
                }
                catch (Exception e) {
                    return e.GetType();
                }
            })
            .Distinct();

        // assert - the interpreted expression invokes the constructor via reflection, which throws here
        outcomes.Should().ContainSingle();
    }

    [Fact]
    public void CreateInstanceShouldNotCallArgumentEquals()
    {
        for (var i = 0; i < ActivatorExt.ConstructorDelegateThreshold + 5; i++) {
            // act
            var arg = new ThrowingEquals();
            var result = (C<object>)typeof(C<object>).CreateInstance<object>(arg);

            // assert
            result.Value.Should().BeSameAs(arg);
        }
    }

    [Fact]
    public void MissingConstructorShouldThrowFromCreateInstanceOnly()
    {
        typeof(R1).GetConstructorDelegate(typeof(string)).Should().BeNull();
        for (var i = 0; i < ActivatorExt.ConstructorDelegateThreshold + 5; i++) {
            // act & assert
            Assert.Throws<MissingMethodException>(() => typeof(R1).CreateInstance("s"));
            Assert.Throws<MissingMethodException>(() => typeof(R1).CreateInstance());
        }
    }

    [Fact]
    public async Task CreateInstanceShouldWorkConcurrently()
    {
        // arrange
        var callCount = ActivatorExt.ConstructorDelegateThreshold * 4;

        // act
        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => Enumerable.Range(0, callCount)
                .Select(i => typeof(T3).CreateInstance(i, "s"))
                .ToArray()));
        var results = await Task.WhenAll(tasks);

        // assert
        foreach (var result in results)
            result.Should().Equal(Enumerable.Range(0, callCount).Select(i => new T3(i, "s")));
        typeof(T3).GetConstructorDelegate(typeof(int), typeof(string))
            .Should().BeSameAs(typeof(T3).GetConstructorDelegate(typeof(int), typeof(string)));
    }

    // Private methods

    private static bool MustCreateDelegates
#if NET8_0_OR_GREATER
        => RuntimeCodegen.Mode != RuntimeCodegenMode.InterpretedExpressions;
#else
        => true;
#endif

    // Nested types

    public readonly record struct S0(int Unused = 0);
    public readonly record struct S1(int A);
    public readonly record struct S2(int A, bool B);
    public readonly record struct S3(int A, bool B, Unit C);
    public readonly record struct S4(int A, bool B, Unit C, string D);
    public readonly record struct S5(int A, bool B, Unit C, string D, double E);

    public record R0();
    public record R1(int A);
    public record R2(int A, bool B);
    public record R3(int A, bool B, Unit C);
    public record R4(int A, bool B, Unit C, string D);
    public record R5(int A, bool B, Unit C, string D, double E);

    public record P0();
    public record P1(int A);
    public record P2(int A, bool B);
    public record P3(int A, bool B, Unit C);
    public record P4(int A, bool B, Unit C, string D);
    public record P5(int A, bool B, Unit C, string D, double E);

    public record PBase(int A);
    public sealed record PDerived(int A) : PBase(A);

    public record H1(int A);
    public record H2(int A);

    public record T1(int A);
    public record T2(int A);
    public record T3(int A, string B);
    public record L1(int A);
    public record L2(int A);
    public record C<T>(T Value);

    public sealed class ThrowingEquals
    {
        public override bool Equals(object? obj)
            => throw new InvalidOperationException("Equals must not be called.");

        public override int GetHashCode()
            => 0;
    }

    public sealed class ThrowingCtor1
    {
        public ThrowingCtor1(int a)
            => throw new InvalidOperationException("Constructor failed.");
    }

    public sealed class Registered;

    public sealed class ThrowingCtor
    {
        public ThrowingCtor()
            => throw new InvalidOperationException("Constructor failed.");
    }
}
