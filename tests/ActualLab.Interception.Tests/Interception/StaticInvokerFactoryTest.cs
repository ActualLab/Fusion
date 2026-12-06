using System.Globalization;
using System.Reflection;
using ActualLab.Interception;
using ActualLab.Interception.Internal;

namespace ActualLab.Tests.Interception;

public class StaticInvokerFactoryTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaticInvokerShouldHandleBothListKinds(bool useGenerics)
    {
        // arrange
        var target = new InvokerTarget();
        using var cts = new CancellationTokenSource();
        var args0 = ArgumentList.Empty;
        var args2 = ArgumentListType.Get(useGenerics, typeof(int), typeof(string)).Factory();
        args2.Set(0, 1);
        args2.Set(1, "a");
        var argsCt = ArgumentListType.Get(useGenerics, typeof(string), typeof(CancellationToken)).Factory();
        argsCt.Set(0, "a");
        argsCt.Set(1, cts.Token);
        // G6 lists keep items 4+ untyped
        var args6 = ArgumentListType.Get(useGenerics,
            typeof(int), typeof(string), typeof(long), typeof(Guid), typeof(int?), typeof(CancellationToken)).Factory();
        args6.Set(0, 1);
        args6.Set(1, "a");
        args6.Set(2, 2L);
        args6.Set(3, Guid.Empty);
        args6.Set<int?>(4, null);
        args6.Set(5, cts.Token);

        // act
        var invoker0 = StaticInvokerFactory.TryCreate(InvokerTarget.GetMethod(nameof(InvokerTarget.Format0)))!;
        var invoker2 = StaticInvokerFactory.TryCreate(InvokerTarget.GetMethod(nameof(InvokerTarget.Format2)))!;
        var invokerCt = StaticInvokerFactory.TryCreate(InvokerTarget.GetMethod(nameof(InvokerTarget.FormatCt)))!;
        var invoker6 = StaticInvokerFactory.TryCreate(InvokerTarget.GetMethod(nameof(InvokerTarget.Format6)))!;
        var invokerVoid = StaticInvokerFactory.TryCreate(InvokerTarget.GetMethod(nameof(InvokerTarget.Record)))!;

        // assert
        invoker0.Invoke(target, args0).Should().BeOfType<Task<string>>().Which.Result.Should().Be("()");
        invoker2.Invoke(target, args2).Should().BeOfType<Task<string>>().Which.Result.Should().Be("1 a");
        ((ValueTask<string>)invokerCt.Invoke(target, argsCt)!).Result.Should().Be("a False");
        ((Task<string>)invoker6.Invoke(target, args6)!).Result.Should().Be($"1 a 2 {Guid.Empty}  False");
        invokerVoid.Invoke(target, args2).Should().BeNull();
        target.Recorded.Should().Be("1 a");
    }

    [Fact]
    public void TryCreateShouldRejectStaticMethods()
    {
        // arrange
        var method = typeof(InvokerTarget).GetMethod(nameof(InvokerTarget.StaticFormat))!;
        var args = ArgumentList.New(1);

        // act
        var staticInvoker = StaticInvokerFactory.TryCreate(method);
        var invoker = args.GetInvoker(method);

        // assert
        staticInvoker.Should().BeNull();
        invoker.Invoke(null, args).Should().Be("1");
    }

    // Nested types

    public sealed class InvokerTarget
    {
        public string Recorded { get; private set; } = "";

        public static MethodInfo GetMethod(string name)
            => typeof(InvokerTarget).GetMethod(name)!;

        public static string StaticFormat(int a)
            => a.ToString(CultureInfo.InvariantCulture);

        public Task<string> Format0()
            => Task.FromResult("()");

        public Task<string> Format2(int a, string b)
            => Task.FromResult($"{a} {b}");

        public ValueTask<string> FormatCt(string a, CancellationToken cancellationToken)
            => new($"{a} {cancellationToken.IsCancellationRequested}");

        public Task<string> Format6(int a, string b, long c, Guid d, int? e, CancellationToken cancellationToken)
            => Task.FromResult($"{a} {b} {c} {d} {e} {cancellationToken.IsCancellationRequested}");

        public void Record(int a, string b)
            => Recorded = $"{a} {b}";
    }
}
