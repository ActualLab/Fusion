namespace ActualLab.Generators.Internal;

// [RS2008] Enable analyzer release tracking for the analyzer project containing rule 'ALG0001'
#pragma warning disable RS2008

/// <summary>
/// Provides diagnostic reporting helpers and debug output utilities
/// for the <see cref="ProxyGenerator"/> source generator.
/// </summary>
public static class DiagnosticsHelpers
{
#if DEBUG_OUTPUT
    public static readonly bool IsDebugOutputEnabled = true;
#else
    public static readonly bool IsDebugOutputEnabled = false;
#endif

    private static readonly DiagnosticDescriptor DebugDescriptor = new(
        id: "ALGDEBUG",
        title: "Debug warning",
        messageFormat: "Debug warning: {0}",
        category: nameof(ProxyGenerator),
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor GenerateProxyTypeProcessedDescriptor = new(
        id: "ALG0001",
        title: "[GenerateProxy]: type processed",
        messageFormat: "[GenerateProxy]: type '{0}' is processed",
        category: nameof(ProxyGenerator),
        DiagnosticSeverity.Info,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnsupportedProxyParameterDescriptor = new(
        id: "ALG0002",
        title: "Unsupported proxy parameter",
        messageFormat: "Proxy member '{0}' has unsupported parameter '{1}': {2}",
        category: nameof(ProxyGenerator),
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor ExcessiveProxyMethodArityDescriptor = new(
        id: "ALG0003",
        title: "Proxy method has too many parameters",
        messageFormat: "Proxy method '{0}' has {1} parameters; at most {2} are supported",
        category: nameof(ProxyGenerator),
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UncoveredRpcJsonTypeDescriptor = new(
        id: "ALG0004",
        title: "RPC type has no System.Text.Json metadata",
        messageFormat: "'{0}' is used by RPC method '{1}', but no JsonSerializerContext covers it, "
            + "so it can't be serialized by the json5 formats under NativeAOT; "
            + "add [JsonSerializable(typeof({0}))] to a JsonSerializerContext, "
            + "or [assembly: IgnoreJsonCoverage(typeof({0}))] if it's never serialized with System.Text.Json",
        category: nameof(SerializationRootsGenerator),
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor UnservedMessagePackTypeDescriptor = new(
        id: "ALG0005",
        title: "MessagePack won't serialize a closed generic type under NativeAOT",
        messageFormat: "MessagePack won't serialize '{0}' under NativeAOT: it serves a closed generic "
            + "[MessagePackObject] type only if '{1}' declares it: add [MessagePackSerializable(typeof({0}))] "
            + "to a partial class there",
        category: nameof(SerializationRootsGenerator),
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
    private static readonly DiagnosticDescriptor InvalidMessagePackGenericFormatterDescriptor = new(
        id: "ALG0006",
        title: "Invalid [MessagePackGenericFormatter] mapping",
        messageFormat: "[MessagePackGenericFormatter] maps '{0}' to '{1}', which is ignored: {2}",
        category: nameof(SerializationRootsGenerator),
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    // Diagnostics

    public static readonly Action<string>? WriteDebug = IsDebugOutputEnabled
        ? WriteDebugImpl
        : null;

    public static void ReportDebug(this SourceProductionContext context, string text, Location? location = null)
    {
        if (IsDebugOutputEnabled)
            context.ReportDiagnostic(DebugWarning(text, location));
    }

    public static void ReportDebug(this SourceProductionContext context, Exception error)
    {
        if (IsDebugOutputEnabled)
            context.ReportDiagnostic(DebugWarning(error));
    }

    public static Diagnostic DebugWarning(string text, Location? location = null)
        => Diagnostic.Create(DebugDescriptor, location ?? Location.None, text);

    public static Diagnostic DebugWarning(Exception error)
    {
#pragma warning disable MA0074
        var text = (error.ToString() ?? "")
            .OrdinalReplace("\r\n", " | ")
            .OrdinalReplace("\n", " | ");
#pragma warning restore MA0074
        return DebugWarning(text);
    }

    public static Diagnostic GenerateProxyTypeProcessedInfo(TypeDeclarationSyntax typeDef)
        => Diagnostic.Create(GenerateProxyTypeProcessedDescriptor, typeDef.GetLocation(), typeDef.Identifier.Text);

    public static Diagnostic UnsupportedProxyParameter(IParameterSymbol parameter, string reason)
        => Diagnostic.Create(
            UnsupportedProxyParameterDescriptor,
            parameter.Locations.FirstOrDefault() ?? Location.None,
            parameter.ContainingSymbol.ToDisplayString(),
            parameter.Name,
            reason);

    public static Diagnostic UnservedMessagePackType(INamedTypeSymbol type)
        => Diagnostic.Create(
            UnservedMessagePackTypeDescriptor,
            type.OriginalDefinition.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None,
            type.ToDisplayString(),
            type.OriginalDefinition.ContainingAssembly.Name);

    public static Diagnostic InvalidMessagePackGenericFormatter(
        AttributeData attribute, ITypeSymbol? type, ITypeSymbol? formatterType, string reason)
        => Diagnostic.Create(
            InvalidMessagePackGenericFormatterDescriptor,
            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? Location.None,
            type?.ToDisplayString() ?? "null",
            formatterType?.ToDisplayString() ?? "null",
            reason);

    public static Diagnostic UncoveredRpcJsonType(ITypeSymbol type, IMethodSymbol method)
        => Diagnostic.Create(
            UncoveredRpcJsonTypeDescriptor,
            method.Locations.FirstOrDefault() ?? Location.None,
            type.ToDisplayString(),
            method.ToDisplayString());

    public static Diagnostic ExcessiveProxyMethodArity(IMethodSymbol method, int maxArity)
        => Diagnostic.Create(
            ExcessiveProxyMethodArityDescriptor,
            method.Locations.FirstOrDefault() ?? Location.None,
            method.ToDisplayString(),
            method.Parameters.Length,
            maxArity);

    // Private methods

    private static void WriteDebugImpl(string message)
    {
#if DEBUG_OUTPUT
        for (var i = 0; i < 5; i++) {
            try {
#pragma warning disable RS1035
                File.AppendAllText("C:/Temp/ActualLab.Generators.txt", message + Environment.NewLine, Encoding.UTF8);
#pragma warning restore RS1035
                return;
            }
            catch (IOException) {
                // Intended
            }
        }
#endif
    }
}
