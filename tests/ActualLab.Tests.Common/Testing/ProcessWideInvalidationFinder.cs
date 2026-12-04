using System.Reflection;
using System.Reflection.Emit;

namespace ActualLab.Tests.Testing;

// Finds the methods of a test assembly that reach ComputedRegistry.InvalidateEverything through the assembly's own
// code: directly, through a lambda, a local function or an async state machine, or through
// DbOperationLogReader.ResolveFrontGap. Calls inside framework code aren't followed: they reach it only on
// operation log coverage loss, which no regular test triggers.
public static class ProcessWideInvalidationFinder
{
    private static readonly (string TypeName, string MethodName)[] Roots = [
        ("ActualLab.Fusion.ComputedRegistry", "InvalidateEverything"),
        ("ActualLab.Fusion.EntityFramework.LogProcessing.DbOperationLogReader`3", "ResolveFrontGap"),
    ];
    private static readonly OpCode[] OneByteOpCodes = new OpCode[256];
    private static readonly OpCode[] TwoByteOpCodes = new OpCode[256];

    static ProcessWideInvalidationFinder()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)) {
            var opCode = (OpCode)field.GetValue(null)!;
            var value = (ushort)opCode.Value;
            if (opCode.Size == 1)
                OneByteOpCodes[value] = opCode;
            else
                TwoByteOpCodes[value & 0xFF] = opCode;
        }
    }

    public static HashSet<(Module Module, int Token)> Find(Assembly assembly)
    {
        var edges = new Dictionary<(Module, int), List<(Module, int)>>();
        var result = new HashSet<(Module Module, int Token)>();
        const BindingFlags allDeclared = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in assembly.GetTypes())
        foreach (var method in type.GetMethods(allDeclared).Cast<MethodBase>().Concat(type.GetConstructors(allDeclared))) {
            var key = (method.Module, method.MetadataToken);
            var targets = new List<(Module, int)>();
            foreach (var callee in GetReferencedMethods(method)) {
                if (IsRoot(callee))
                    result.Add(key);
                else if (callee.Module == method.Module)
                    targets.Add((callee.Module, callee.MetadataToken));
            }
            if (method.GetCustomAttribute<StateMachineAttribute>() is { } stateMachine)
                targets.AddRange(stateMachine.StateMachineType.GetMethods(allDeclared)
                    .Select(m => (m.Module, m.MetadataToken)));
            edges[key] = targets;
        }

        bool isChanged;
        do {
            isChanged = false;
            foreach (var (key, targets) in edges)
                if (!result.Contains(key) && targets.Any(result.Contains))
                    isChanged |= result.Add(key);
        } while (isChanged);
        return result;
    }

    // Private methods

    private static bool IsRoot(MethodBase method)
    {
        if (method.DeclaringType is not { } type)
            return false;

        var typeName = (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName;
        return Roots.Any(r => r.MethodName == method.Name && r.TypeName == typeName);
    }

    private static List<MethodBase> GetReferencedMethods(MethodBase method)
    {
        var result = new List<MethodBase>();
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null)
            return result;

        var typeArgs = method.DeclaringType is { IsGenericType: true } declaringType
            ? declaringType.GetGenericArguments()
            : null;
        var methodArgs = method is MethodInfo { IsGenericMethod: true } methodInfo
            ? methodInfo.GetGenericArguments()
            : null;
        var i = 0;
        while (i < il.Length) {
            var opCode = il[i] == 0xFE ? TwoByteOpCodes[il[i + 1]] : OneByteOpCodes[il[i]];
            i += il[i] == 0xFE ? 2 : 1;
            switch (opCode.OperandType) {
            case OperandType.InlineNone:
                break;
            case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar:
                i += 1;
                break;
            case OperandType.InlineVar:
                i += 2;
                break;
            case OperandType.InlineI8 or OperandType.InlineR:
                i += 8;
                break;
            case OperandType.InlineSwitch:
                i += 4 + 4 * BitConverter.ToInt32(il, i);
                break;
            case OperandType.InlineMethod:
                if (TryResolveMethod(method.Module, BitConverter.ToInt32(il, i), typeArgs, methodArgs) is { } callee)
                    result.Add(callee);
                i += 4;
                break;
            default:
                i += 4;
                break;
            }
        }
        return result;
    }

    private static MethodBase? TryResolveMethod(Module module, int token, Type[]? typeArgs, Type[]? methodArgs)
    {
        try {
            return module.ResolveMethod(token, typeArgs, methodArgs);
        }
        catch (Exception e) when (e is ArgumentException or TypeLoadException or FileNotFoundException) {
            return null;
        }
    }
}
