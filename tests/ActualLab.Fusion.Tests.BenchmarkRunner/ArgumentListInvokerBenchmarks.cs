using System.Reflection;
using ActualLab.Interception;
using ActualLab.Interception.Internal;
using BenchmarkDotNet.Attributes;

namespace ActualLab.Fusion.Tests.BenchmarkRunner;

[MemoryDiagnoser]
public class ArgumentListInvokerBenchmarks
{
    private const int OperationCount = 65_536;
    private static readonly CancellationTokenSource CancellationTokenSource = new();

    private readonly object _target = new InvokerTarget();
    private ArgumentList _arguments = null!;
    private Func<object?, ArgumentList, object?> _invoker = null!;

    [Params("S", "G")]
    public string ListKind { get; set; } = "";

    [Params("long,string", "string,string", "6 mixed", "string,CT", "long,string,CT", "5 mixed,CT")]
    public string Signature { get; set; } = "";

    [GlobalSetup(Target = nameof(Emitted))]
    public void SetupEmitted()
        => Setup(useStaticInvokers: false);

    [GlobalSetup(Target = nameof(Static))]
    public void SetupStatic()
        => Setup(useStaticInvokers: true);

    [Benchmark(Baseline = true, OperationsPerInvoke = OperationCount)]
    public object? Emitted()
        => Run();

    [Benchmark(OperationsPerInvoke = OperationCount)]
    public object? Static()
        => Run();

    // Private methods

    private void Setup(bool useStaticInvokers)
    {
        var ct = CancellationTokenSource.Token;
        var guid = Guid.NewGuid();
        var (methodName, items) = Signature switch {
            "long,string" => (nameof(IInvokerTarget.ValueRef), new object?[] { 1L, "x" }),
            "string,string" => (nameof(IInvokerTarget.RefRef), new object?[] { "i", "x" }),
            "6 mixed" => (nameof(IInvokerTarget.Mixed6), new object?[] { 1, "a", 2L, guid, 3, "b" }),
            "string,CT" => (nameof(IInvokerTarget.RefCt), new object?[] { "i", ct }),
            "long,string,CT" => (nameof(IInvokerTarget.ValueRefCt), new object?[] { 1L, "x", ct }),
            "5 mixed,CT" => (nameof(IInvokerTarget.Mixed5Ct), new object?[] { 1, "a", 2L, guid, 3, ct }),
            _ => throw new ArgumentOutOfRangeException(nameof(Signature)),
        };
        var method = typeof(IInvokerTarget).GetMethod(methodName)!;
        var itemTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
        _arguments = ArgumentListType.Get(ListKind == "G", itemTypes).Factory.Invoke();
        for (var i = 0; i < items.Length; i++)
            _arguments.SetUntyped(i, items[i]);

        _invoker = useStaticInvokers
            ? StaticInvokerFactory.TryCreate(method)!
            : _arguments.GetInvoker(method);
        // Emitted invokers are DynamicMethods with no declaring type
        var isEmitted = _invoker.Method.DeclaringType is null;
        if (isEmitted == useStaticInvokers)
            throw new InvalidOperationException(
                $"Wrong invoker kind: {_invoker.Method}. Run it where ArgumentList.PreferDynamicInvokers is true.");
    }

    private object? Run()
    {
        var invoker = _invoker;
        var target = _target;
        var arguments = _arguments;
        object? result = null;
        for (var i = 0; i < OperationCount; i++)
            result = invoker.Invoke(target, arguments);
        return result;
    }

    // Nested types

    public interface IInvokerTarget
    {
        Task<int> ValueRef(long a, string b);
        Task<int> RefRef(string a, string b);
        Task<int> Mixed6(int a, string b, long c, Guid d, int? e, string f);
        Task<int> RefCt(string a, CancellationToken cancellationToken);
        Task<int> ValueRefCt(long a, string b, CancellationToken cancellationToken);
        Task<int> Mixed5Ct(int a, string b, long c, Guid d, int? e, CancellationToken cancellationToken);
    }

    public sealed class InvokerTarget : IInvokerTarget
    {
        private static readonly Task<int> Completed = Task.FromResult(1);

        public Task<int> ValueRef(long a, string b) => Completed;
        public Task<int> RefRef(string a, string b) => Completed;
        public Task<int> Mixed6(int a, string b, long c, Guid d, int? e, string f) => Completed;
        public Task<int> RefCt(string a, CancellationToken cancellationToken) => Completed;
        public Task<int> ValueRefCt(long a, string b, CancellationToken cancellationToken) => Completed;
        public Task<int> Mixed5Ct(int a, string b, long c, Guid d, int? e, CancellationToken cancellationToken)
            => Completed;
    }
}
