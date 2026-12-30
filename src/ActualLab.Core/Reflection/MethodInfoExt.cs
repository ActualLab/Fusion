using ActualLab.Internal;
using ActualLab.OS;

namespace ActualLab.Reflection;

/// <summary>
/// Extension methods for <see cref="MethodInfo"/> providing attribute lookup
/// with interface and base type inheritance.
/// </summary>
public static class MethodInfoExt
{
    private const BindingFlags AnyMethodBindingFlags
        = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly ConcurrentDictionary<MethodInfo, MethodInfo?> BaseOrDeclaringMethodCache
        = new(HardwareInfo.ProcessorCountPo2, 131);
    private static readonly ConcurrentDictionary<(Type, string), MethodInfo?> MethodInfoByRpcStyleNameCache = new();
    private static readonly ConcurrentDictionary<MethodInfo, string> RpcStyleNameByMethodInfoCache = new();
    private static readonly string[] LengthSuffixes = Enumerable.Range(0, 16).Select(i => $":{i}").ToArray();

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static MethodInfo? GetBaseOrDeclaringMethod(this MethodInfo method)
    {
        if (method is null)
            throw new ArgumentNullException(nameof(method));
        if (method.IsConstructedGenericMethod())
            return method.GetGenericMethodDefinition();
        if (!method.IsVirtual || method.IsStatic || method.DeclaringType!.IsInterface)
            return null!;

        return BaseOrDeclaringMethodCache.GetOrAdd(method, method1 => {
            var declaringType = method1.DeclaringType;
            var baseType = method1.ReflectedType == declaringType
                ? declaringType!.BaseType
                : declaringType;
            if (baseType is null)
                return null;

            var veryBaseMethod = method1.GetBaseDefinition();
            var bindingFlags = BindingFlags.Instance
                | (method1.IsPublic ? BindingFlags.Public : BindingFlags.NonPublic);
            var baseMethod = baseType
                .GetMethods(bindingFlags)
                .SingleOrDefault(m => m.GetBaseDefinition() == veryBaseMethod);
            return baseMethod;
        });
    }

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static TAttr? GetAttribute<TAttr>(this MethodInfo method, bool inheritFromInterfaces, bool inheritFromBaseTypes)
        where TAttr : Attribute
    {
        if (method.IsConstructedGenericMethod())
            method = method.GetGenericMethodDefinition();
        var methodDef = method.GetBaseDefinition();
        return GetAttributeInternal<TAttr>(method, methodDef, inheritFromInterfaces, inheritFromBaseTypes);
    }

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static List<TAttr> GetAttributes<TAttr>(this MethodInfo method, bool inheritFromInterfaces, bool inheritFromBaseTypes)
        where TAttr : Attribute
    {
        if (method.IsConstructedGenericMethod())
            method = method.GetGenericMethodDefinition();
        var methodDef = method.GetBaseDefinition();
        var result = new List<TAttr>();
        AddAttributes(result, new HashSet<Type>(), method, methodDef, inheritFromInterfaces, inheritFromBaseTypes);
        return result;
    }

    public static string ToShortString(this MethodInfo method,
        bool addReflectedType = false,
        bool addReturnType = false)
    {
        var sb = StringBuilderExt.Acquire();
        if (addReflectedType && method.ReflectedType is { } reflectedType)
            sb.Append(reflectedType.GetName()).Append('.');
        sb.Append(method.Name).Append('(');
        var mustAddComma = false;
        foreach (var parameter in method.GetParameters()) {
            if (mustAddComma)
                sb.Append(", ");
            else
                mustAddComma = true;
            sb.Append(parameter.ParameterType.GetName());
        }
        sb.Append(')');
        if (addReturnType)
            sb.Append(" -> ").Append(method.ReturnType.GetName());
        return sb.ToStringAndRelease();
    }

    public static string GetRpcStyleName(this MethodInfo method)
        => RpcStyleNameByMethodInfoCache.GetOrAdd(method,
            static m => {
                var length = m.GetParameters().Length;
                return length < LengthSuffixes.Length
                    ? m.Name + LengthSuffixes[length]
                    : $"{m.Name}:{length:D}";
            });

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static MethodInfo GetByRpcStyleName(Type type, string rpcStyleName)
        => TryGetByRpcStyleName(type, rpcStyleName)
            ?? throw Errors.RpcStyleMethodNotFound(type, rpcStyleName);

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    public static MethodInfo? TryGetByRpcStyleName(Type type, string rpcStyleName)
        => MethodInfoByRpcStyleNameCache.GetOrAdd((type.NonProxyType(), rpcStyleName),
            static key => {
                var (type, methodName) = key;
                var methods = FindByRpcStyleName(type.GetMethods(AnyMethodBindingFlags), methodName);
                if (methods.Length == 0 && type.IsInterface) // Type.GetMethods skips the inherited interface methods
                    methods = FindByRpcStyleName(
                        type.GetAllInterfaceMethods(AnyMethodBindingFlags, static t => t.IsInterface), methodName);
                return methods.Length == 1
                    ? methods[0]
                    : null; // Not found or ambiguous - the caller reports & skips it
            });

    // Private methods

    private static MethodInfo[] FindByRpcStyleName(IEnumerable<MethodInfo> methods, string rpcStyleName)
        => methods
            .Where(m => string.Equals(m.GetRpcStyleName(), rpcStyleName, StringComparison.Ordinal))
            .ToArray();

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    private static TAttr? GetAttributeInternal<TAttr>(MethodInfo method, MethodInfo methodDef, bool inheritFromInterfaces, bool inheritFromBaseTypes)
        where TAttr : Attribute
    {
        var isEndOfChain = method == methodDef;
        if (isEndOfChain || method.DeclaringType == method.ReflectedType) {
            var attr = method.GetCustomAttributes(inherit: false).OfType<TAttr>().FirstOrDefault();
            if (attr is not null)
                return attr;
        }
        var type = method.ReflectedType;
        var baseType = method.DeclaringType;
        if (baseType == type)
            baseType = type!.BaseType;

        if (inheritFromInterfaces && !type!.IsInterface) {
            var interfaces = type.GetInterfaces().ToHashSet();
            if (baseType is not null)
                interfaces.ExceptWith(baseType.GetInterfaces());
            foreach (var @interface in interfaces) {
                var map = type.GetInterfaceMap(@interface);
                var targetMethods = map.TargetMethods;
                for (var index = 0; index < targetMethods.Length; index++) {
                    var targetMethod = targetMethods[index];
                    if (targetMethod != method)
                        continue;
                    var iMethod = map.InterfaceMethods[index];
                    var attr = iMethod.GetCustomAttributes(inherit: false).OfType<TAttr>().FirstOrDefault();
                    if (attr is not null)
                        return attr;
                }
            }
        }
        if (inheritFromBaseTypes && baseType is not null && !isEndOfChain) {
            var baseMethod = method.GetBaseOrDeclaringMethod();
            if (baseMethod is null)
                return null;
            return GetAttributeInternal<TAttr>(baseMethod, methodDef, inheritFromInterfaces, inheritFromBaseTypes);
        }
        return null;
    }

    [RequiresUnreferencedCode(UnreferencedCode.Reflection)]
    private static void AddAttributes<TAttr>(List<TAttr> result, HashSet<Type> excluded, MethodInfo method, MethodInfo methodDef, bool inheritFromInterfaces, bool inheritFromBaseTypes)
        where TAttr : Attribute
    {
        var isEndOfChain = method == methodDef;
        if (isEndOfChain || method.DeclaringType == method.ReflectedType)
            result.AddRange(method.GetCustomAttributes(inherit: false).OfType<TAttr>());
        var type = method.ReflectedType;
        var baseType = method.DeclaringType;
        if (baseType == type)
            baseType = type!.BaseType;

        if (inheritFromInterfaces && !type!.IsInterface) {
            var interfaces = type.GetInterfaces().ToHashSet();
            if (baseType is not null)
                interfaces.ExceptWith(baseType.GetInterfaces());
            foreach (var @interface in interfaces) {
                if (!excluded.Add(@interface))
                    continue;
                var map = type.GetInterfaceMap(@interface);
                var targetMethods = map.TargetMethods;
                for (var index = 0; index < targetMethods.Length; index++) {
                    var targetMethod = targetMethods[index];
                    if (targetMethod != method)
                        continue;
                    var iMethod = map.InterfaceMethods[index];
                    result.AddRange(iMethod.GetCustomAttributes(inherit: false).OfType<TAttr>());
                }
            }
        }
        if (inheritFromBaseTypes && baseType is not null && !isEndOfChain) {
            var baseMethod = method.GetBaseOrDeclaringMethod();
            if (baseMethod is not null)
                AddAttributes(result, excluded, baseMethod, methodDef, inheritFromInterfaces, inheritFromBaseTypes);
        }
    }
}
