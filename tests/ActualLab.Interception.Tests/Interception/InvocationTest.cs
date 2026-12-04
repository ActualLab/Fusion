using System.Reflection;
using ActualLab.Interception;
using ActualLab.Reflection;

namespace ActualLab.Tests.Interception;

public class InvocationTest
{
    private static readonly MethodInfo AddMethod = typeof(Sample).GetMethod(nameof(Sample.Add))!;
    private static readonly MethodInfo LogMethod = typeof(Sample).GetMethod(nameof(Sample.Log))!;
    private static readonly ProxyMethodTable MethodTable = new(typeof(Sample), [AddMethod, LogMethod]);

    [Fact]
    public void ConstructorShouldRejectIndexOutsideOfMethodTable()
    {
        // act
        var error = Record.Exception(() => new Invocation(
            new Sample(), MethodTable, 2, ArgumentList.Empty, (Action<ArgumentList>)(_ => { })));

        // assert
        error.Should().BeOfType<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void InvokeInterceptedShouldCallMatchingDelegate()
    {
        // arrange
        var logged = (string?)null;
        var proxy = new Sample();
        var logInvocation = new Invocation(
            proxy, MethodTable, 1, ArgumentList.New("x"), (Action<ArgumentList>)(args => logged = args.Get<string>(0)));
        var add = (Func<ArgumentList, int>)(args => args.Get<int>(0) + args.Get<int>(1));
        var addInvocation = new Invocation(proxy, MethodTable, 0, ArgumentList.New(2, 3), add);

        // act
        logInvocation.InvokeIntercepted();
        var sum = addInvocation.InvokeIntercepted<int>();
        var wrongResultTypeError = Record.Exception(() => addInvocation.InvokeIntercepted<string>());
        var wrongVoidError = Record.Exception(() => addInvocation.InvokeIntercepted());
        var replaced = addInvocation.With(ArgumentList.New(10, 20)).InvokeIntercepted<int>();

        // assert
        logged.Should().Be("x");
        sum.Should().Be(5);
        replaced.Should().Be(30);
        wrongResultTypeError.Should().BeOfType<InvalidOperationException>();
        wrongVoidError.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public void DescriptionsShouldNameProxyMethodAndArguments()
    {
        // arrange
        var invocation = new Invocation(
            new Sample(), MethodTable, 0, ArgumentList.New(2, 3), (Func<ArgumentList, int>)(_ => 0));

        // act
        var formatted = invocation.Format();
        var methodRef = invocation.MethodRef;

        // assert
        formatted.Should().Be($"{typeof(Sample).GetName()}.Add(2, 3)");
        invocation.ToString().Should().Be("Invocation(sample, Add, (2, 3))");
        invocation.Method.Should().BeSameAs(AddMethod);
        invocation.InterfaceProxyTarget.Should().BeNull();
        methodRef.Method.Should().BeSameAs(AddMethod);
        methodRef.ToString().Should().Be($"ProxyMethodRef({typeof(Sample).GetName()}, 0)");
    }

    [Fact]
    public void ProxyMethodTableShouldIndexMethods()
    {
        // act
        var first = MethodTable[0];
        var unknownIndex = MethodTable.GetIndex(typeof(object).GetMethod(nameof(ToString))!);

        // assert
        first.Should().BeSameAs(AddMethod);
        MethodTable.Length.Should().Be(2);
        MethodTable.GetIndex(LogMethod).Should().Be(1);
        unknownIndex.Should().Be(-1);
        MethodTable.ToString().Should().Be($"ProxyMethodTable({typeof(Sample).GetName()}, 2 method(s))");
    }

    // Nested types

    public sealed class Sample
    {
        public int Add(int a, int b) => a + b;
        public void Log(string message) { }

        public override string ToString() => "sample";
    }
}
