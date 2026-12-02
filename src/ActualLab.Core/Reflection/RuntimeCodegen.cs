using System.Reflection.Emit;

namespace ActualLab.Reflection;

/// <summary>
/// Defines runtime code generation strategy values.
/// </summary>
public enum RuntimeCodegenMode
{
    DynamicMethods = 0,
    InterpretedExpressions = 1,
    CompiledExpressions = 3,
}

/// <summary>
/// Detects and controls the runtime code generation mode (dynamic methods vs.
/// expression trees).
/// </summary>
public static class RuntimeCodegen
{
    private static readonly LazySlim<RuntimeCodegenMode> DefaultModeLazy = new(static () => {
#if NETSTANDARD2_0
        try {
            _ = new DynamicMethod("_IsDynamicCodeSupported", typeof(void), []);
            return RuntimeCodegenMode.DynamicMethods;
        }
        catch {
            return RuntimeCodegenMode.InterpretedExpressions;
        }
#else
        return RuntimeFeature.IsDynamicCodeSupported
            ? RuntimeCodegenMode.DynamicMethods
            : RuntimeCodegenMode.InterpretedExpressions;
#endif
    });

    // Fires whenever ActivatorExt or MemberInfoExt create a delegate - i.e. exactly where
    // a pre-registered delegate would have avoided the codegen. Set it to profile what to register.
    public static Action<MemberInfo, Type[]>? OnCreateDelegate { get; set; }
#if NET8_0_OR_GREATER
    // A reused ConstructorInvoker / MethodInvoker emits and JITs a dynamic method on its second call,
    // and so do ConstructorInfo.Invoke and MethodInfo.Invoke, so a new invoker per call avoids codegen.
    // .NET 12 is going to reverse this: see IntrinsicInvokeHelper in dotnet/runtime.
    internal static readonly bool MustCreateInvokerPerCall = Environment.Version.Major < 12;
#endif
    public static RuntimeCodegenMode NativeMode => DefaultModeLazy.Value;
    public static RuntimeCodegenMode Mode { get; set; }
#if USE_DYNAMIC_METHODS
        = NativeMode;
#else
        = RuntimeCodegenMode.InterpretedExpressions;
#endif
}
