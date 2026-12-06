// ReSharper disable ArrangeConstructorOrDestructorBody
using ActualLab.Interception.Internal;
using ActualLab.Trimming;

namespace ActualLab.Interception.Internal
{
    public sealed class StaticFuncInvokerFactory<TTarget, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, TResult>)untypedMethod;
            return (target, _) => method.Invoke((TTarget)target!);
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG1<T0> g) {
                    return method.Invoke((TTarget)target!, g.Item0);
                }

                var s = (ArgumentListS1)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG2<T0, T1> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1);
                }

                var s = (ArgumentListS2)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG3<T0, T1, T2> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2);
                }

                var s = (ArgumentListS3)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG4<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3);
                }

                var s = (ArgumentListS4)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, T4, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG5<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!);
                }

                var s = (ArgumentListS5)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, T4, T5, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG6<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!);
                }

                var s = (ArgumentListS6)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, T4, T5, T6, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG7<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!);
                }

                var s = (ArgumentListS7)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG8<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!, (T7)g.Item7!);
                }

                var s = (ArgumentListS8)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!, (T7)s.Item7!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG9<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!, (T7)g.Item7!, (T8)g.Item8!);
                }

                var s = (ArgumentListS9)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!, (T7)s.Item7!, (T8)s.Item8!);
            };
        }
    }

    public sealed class StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Func<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG10<T0, T1, T2, T3> g) {
                    return method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!, (T7)g.Item7!, (T8)g.Item8!, (T9)g.Item9!);
                }

                var s = (ArgumentListS10)args;
                return method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!, (T7)s.Item7!, (T8)s.Item8!, (T9)s.Item9!);
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget>)untypedMethod;
            return (target, _) => {
                method.Invoke((TTarget)target!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG1<T0> g) {
                    method.Invoke((TTarget)target!, g.Item0);
                    return null;
                }

                var s = (ArgumentListS1)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG2<T0, T1> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1);
                    return null;
                }

                var s = (ArgumentListS2)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG3<T0, T1, T2> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2);
                    return null;
                }

                var s = (ArgumentListS3)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG4<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3);
                    return null;
                }

                var s = (ArgumentListS4)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3, T4>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG5<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!);
                    return null;
                }

                var s = (ArgumentListS5)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3, T4, T5>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG6<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!);
                    return null;
                }

                var s = (ArgumentListS6)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3, T4, T5, T6>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG7<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!);
                    return null;
                }

                var s = (ArgumentListS7)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3, T4, T5, T6, T7>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG8<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!, (T7)g.Item7!);
                    return null;
                }

                var s = (ArgumentListS8)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!, (T7)s.Item7!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG9<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!, (T7)g.Item7!, (T8)g.Item8!);
                    return null;
                }

                var s = (ArgumentListS9)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!, (T7)s.Item7!, (T8)s.Item8!);
                return null;
            };
        }
    }

    public sealed class StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9> : StaticInvokerFactory
    {
        public override Func<object?, ArgumentList, object?> Create(Delegate untypedMethod)
        {
            var method = (Action<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>)untypedMethod;
            return (target, args) => {
                if (InterceptionFeatures.ArgumentListAllowGenerics && args is ArgumentListG10<T0, T1, T2, T3> g) {
                    method.Invoke((TTarget)target!, g.Item0, g.Item1, g.Item2, g.Item3, (T4)g.Item4!, (T5)g.Item5!, (T6)g.Item6!, (T7)g.Item7!, (T8)g.Item8!, (T9)g.Item9!);
                    return null;
                }

                var s = (ArgumentListS10)args;
                method.Invoke((TTarget)target!, (T0)s.Item0!, (T1)s.Item1!, (T2)s.Item2!, (T3)s.Item3!, (T4)s.Item4!, (T5)s.Item5!, (T6)s.Item6!, (T7)s.Item7!, (T8)s.Item8!, (T9)s.Item9!);
                return null;
            };
        }
    }
}

namespace ActualLab.Interception.Trimming
{
    public static partial class ArgumentListCodeKeeper
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, TResult>>();
            new StaticFuncInvokerFactory<TTarget, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, T4, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, T4, T5, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, T4, T5, T6, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T7>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T7,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T8>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticFuncInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T7,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T8,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T9>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Func<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>>();
            CodeKeeper.Keep<StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>>();
            new StaticFuncInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9, TResult>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget>>();
            new StaticActionInvokerFactory<TTarget>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0>>();
            new StaticActionInvokerFactory<TTarget, T0>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1>>();
            new StaticActionInvokerFactory<TTarget, T0, T1>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3, T4>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3, T4, T5>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3, T4, T5, T6>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T7>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3, T4, T5, T6, T7>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T7,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T8>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8>().Create(null!);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepStaticActionInvoker<
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TTarget,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T0,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T1,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T2,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T3,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T4,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T5,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T6,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T7,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T8,
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T9>()
        {
            if (CodeKeeper.AlwaysTrue)
                return;

            CodeKeeper.Keep<Action<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>();
            CodeKeeper.Keep<StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>>();
            new StaticActionInvokerFactory<TTarget, T0, T1, T2, T3, T4, T5, T6, T7, T8, T9>().Create(null!);
        }
    }
}
