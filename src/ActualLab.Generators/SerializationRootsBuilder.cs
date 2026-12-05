namespace ActualLab.Generators;
using static DiagnosticsHelpers;

// Collects the closed generic types this assembly's declarations use (plus the ones nested in
// the serializable types they reference), maps each to the closed formatter types serializers
// instantiate for it via reflection, and roots those from a module initializer.
internal sealed partial class SerializationRootsBuilder
{
    private const string CodeKeeperTypeName = "global::ActualLab.Trimming.CodeKeeper";
    private const string RootsTypeName = "ActualLabSerializationRoots";
    private const string MessagePackFactoryTypeName = "ActualLabMessagePackFormatterFactory";
    // Bounds the walk: [DataContract] class Node<T> { public Node<List<T>> Next; } expands forever
    private const int MaxDepth = 8;
    // Generic type definition -> its formatter definition, generic over the buffers and its type arguments.
    // MessagePack closes these via MakeGenericType, which NativeAOT can't do, so the generated factory creates them.
    // ActualLab's ones are the formatters DefaultMessagePackFormatterFactory.RegisterFormatters registers.
    private static readonly (string TypeName, string FormatterTypeName)[] MessagePackGenericFormatters = [
        ("System.Collections.Generic.List`1", "MessagePack.Formatters.ListFormatter`3"),
        ("System.Collections.Generic.Dictionary`2", "MessagePack.Formatters.DictionaryFormatter`4"),
        ("System.Nullable`1", "MessagePack.Formatters.NullableFormatter`3"),
        ("ActualLab.Option`1", "ActualLab.Serialization.Internal.OptionMessagePackFormatter`3"),
        ("ActualLab.Result`1", "ActualLab.Serialization.Internal.ResultMessagePackFormatter`3"),
        ("ActualLab.Api.ApiArray`1", "ActualLab.Api.Internal.ApiArrayMessagePackFormatter`3"),
        ("ActualLab.Api.ApiList`1", "ActualLab.Api.Internal.ApiListMessagePackFormatter`3"),
        ("ActualLab.Api.ApiSet`1", "ActualLab.Api.Internal.ApiSetMessagePackFormatter`3"),
        ("ActualLab.Api.ApiMap`2", "ActualLab.Api.Internal.ApiMapMessagePackFormatter`4"),
        ("ActualLab.Api.ApiOption`1", "ActualLab.Api.Internal.ApiOptionMessagePackFormatter`3"),
        ("ActualLab.Api.ApiNullable`1", "ActualLab.Api.Internal.ApiNullableMessagePackFormatter`3"),
        ("ActualLab.Api.ApiNullable8`1", "ActualLab.Api.Internal.ApiNullable8MessagePackFormatter`3"),
        ("ActualLab.Serialization.Box`1", "ActualLab.Serialization.Internal.BoxMessagePackFormatter`3"),
        ("ActualLab.Serialization.MutableBox`1", "ActualLab.Serialization.Internal.MutableBoxMessagePackFormatter`3"),
        ("ActualLab.Serialization.UniSerialized`1",
            "ActualLab.Serialization.Internal.UniSerializedMessagePackFormatter`3"),
        ("ActualLab.Serialization.TypeDecoratingUniSerialized`2",
            "ActualLab.Serialization.Internal.TypeDecoratingUniSerializedMessagePackFormatter`4"),
        ("ActualLab.Collections.PropertyBag`1", "ActualLab.Serialization.Internal.PropertyBagMessagePackFormatter`3"),
        ("ActualLab.Collections.Internal.PropertyBagItem`1",
            "ActualLab.Serialization.Internal.PropertyBagItemMessagePackFormatter`3"),
        ("ActualLab.Collections.ImmutableBimap`2",
            "ActualLab.Collections.Internal.ImmutableBimapMessagePackFormatter`4"),
        ("ActualLab.Compliance.SanitizedString`1",
            "ActualLab.Compliance.Internal.SanitizedStringMessagePackFormatter`3"),
    ];
    private const string MessagePackGenericFormatterAttributeTypeName
        = "ActualLab.Serialization.MessagePackGenericFormatterAttribute";
    private const string PrecompiledMessagePackFactoryTypeName
        = "ActualLab.Serialization.PrecompiledMessagePackFormatterFactory";
    private const string MessagePackArrayFormatterTypeName = "MessagePack.Formatters.ArrayFormatter`3";
    // The formatters MessagePack's EnumFormatterFactory<T> picks by the enum's underlying type
    private static readonly (SpecialType UnderlyingType, string FormatterTypeName)[] MessagePackEnumFormatters = [
        (SpecialType.System_Byte, "MessagePack.Formatters.EnumByteFormatter`3"),
        (SpecialType.System_SByte, "MessagePack.Formatters.EnumSByteFormatter`3"),
        (SpecialType.System_Int16, "MessagePack.Formatters.EnumInt16Formatter`3"),
        (SpecialType.System_UInt16, "MessagePack.Formatters.EnumUInt16Formatter`3"),
        (SpecialType.System_Int32, "MessagePack.Formatters.EnumInt32Formatter`3"),
        (SpecialType.System_UInt32, "MessagePack.Formatters.EnumUInt32Formatter`3"),
        (SpecialType.System_Int64, "MessagePack.Formatters.EnumInt64Formatter`3"),
        (SpecialType.System_UInt64, "MessagePack.Formatters.EnumUInt64Formatter`3"),
    ];
    // Its constructor takes the key comparer: MessagePack's own factory passes null too
    private const string MessagePackDictionaryFormatterTypeName = "MessagePack.Formatters.DictionaryFormatter`4";

    private readonly Compilation _compilation;
    private readonly CancellationToken _cancellationToken;
    // The shallowest depth each type was visited at: one first reached deep, where the depth limit
    // cut its members off, is visited again when it's reached shallower
    private readonly Dictionary<ITypeSymbol, int> _visitedTypes = new(SymbolEqualityComparer.Default);
    private readonly List<ITypeSymbol> _closedTypes = new();
    private readonly ImmutableArray<Diagnostic>.Builder _diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
    private readonly INamedTypeSymbol? _messagePackObjectAttribute;
    private readonly INamedTypeSymbol? _messagePackSerializableAttribute;
    private readonly Dictionary<INamedTypeSymbol, INamedTypeSymbol> _messagePackGenericFormatters
        = new(SymbolEqualityComparer.Default);
    // The definitions mapped with [MessagePackGenericFormatter]: PrecompiledMessagePackFormatterFactory serves them
    private readonly HashSet<INamedTypeSymbol> _declaredMessagePackGenericTypes = new(SymbolEqualityComparer.Default);
    private readonly INamedTypeSymbol? _messagePackArrayFormatter;
    private readonly Dictionary<SpecialType, INamedTypeSymbol> _messagePackEnumFormatters = new();
    private readonly INamedTypeSymbol? _messagePackFormatterAttribute;
    private readonly INamedTypeSymbol? _messagePackDictionaryFormatter;
    // Value type -> the formatter construction expression, with TWriteBuffer and TReadBuffer as the buffer types
    private readonly SortedDictionary<string, MessagePackFormatterEntry> _messagePackFormatters
        = new(StringComparer.Ordinal);
    // The closed types the [MessagePackSerializable] attributes of an assembly declare
    private readonly Dictionary<IAssemblySymbol, HashSet<ITypeSymbol>> _messagePackSerializableTypes
        = new(SymbolEqualityComparer.Default);
    private readonly INamedTypeSymbol? _dataContractAttribute;
    private readonly INamedTypeSymbol? _obsoleteAttribute;
    private readonly INamedTypeSymbol? _rpcStreamType;

    public static SerializationRootsResult Build(Compilation compilation, CancellationToken cancellationToken)
    {
        if (compilation.GetTypeByMetadataName("ActualLab.Trimming.CodeKeeper") is null)
            return SerializationRootsResult.None;
        // NativeAOT targets have it; older targets don't need the roots
        if (compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ModuleInitializerAttribute") is null)
            return SerializationRootsResult.None;

        var builder = new SerializationRootsBuilder(compilation, cancellationToken);
        builder.CollectDeclaredTypes(compilation.Assembly.GlobalNamespace);
        builder.CollectCalledMethodTypeArguments();
        builder.CollectJsonSerializableTypes();
        var statements = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in builder._closedTypes) {
            builder.AddMessagePackFormatter(type);
            builder.AddSystemJsonRoots(type, statements);
        }
        var assemblyAttributes = new List<string>();
        if (builder.GetJsonSerializableTypesAttribute() is { } jsonSerializableTypesAttribute)
            assemblyAttributes.Add(jsonSerializableTypesAttribute);
        var messagePackFormatters = builder._messagePackFormatters.Values.ToList();
        var code = statements.Count == 0 && assemblyAttributes.Count == 0 && messagePackFormatters.Count == 0
            ? null
            : BuildSource(assemblyAttributes, statements, messagePackFormatters);
        builder._diagnostics.AddRange(builder.GetSystemJsonDiagnostics());
        return new SerializationRootsResult(code, builder._diagnostics.ToImmutable());
    }

    private SerializationRootsBuilder(Compilation compilation, CancellationToken cancellationToken)
    {
        _compilation = compilation;
        _cancellationToken = cancellationToken;
        _messagePackObjectAttribute = compilation.GetTypeByMetadataName("MessagePack.MessagePackObjectAttribute");
        _messagePackSerializableAttribute = compilation.GetTypeByMetadataName(
            "MessagePack.MessagePackSerializableAttribute");
        _dataContractAttribute = compilation.GetTypeByMetadataName(
            "System.Runtime.Serialization.DataContractAttribute");
        _obsoleteAttribute = compilation.GetTypeByMetadataName("System.ObsoleteAttribute");
        _rpcStreamType = compilation.GetTypeByMetadataName("ActualLab.Rpc.RpcStream`1");
        InitializeSystemJson();
        // MessagePack v4+ only: its formatters are generic over the buffers
        if (compilation.GetTypeByMetadataName("MessagePack.IMessagePackFormatter`3") is null)
            return;

        foreach (var (typeName, formatterTypeName) in MessagePackGenericFormatters) {
            var type = compilation.GetTypeByMetadataName(typeName);
            var formatterType = compilation.GetTypeByMetadataName(formatterTypeName);
            if (type is not null && formatterType is not null)
                _messagePackGenericFormatters[type] = formatterType;
        }
        AddDeclaredMessagePackGenericFormatters();
        _messagePackArrayFormatter = compilation.GetTypeByMetadataName(MessagePackArrayFormatterTypeName);
        foreach (var (underlyingType, formatterTypeName) in MessagePackEnumFormatters)
            if (compilation.GetTypeByMetadataName(formatterTypeName) is { } enumFormatterType)
                _messagePackEnumFormatters[underlyingType] = enumFormatterType;
        _messagePackFormatterAttribute = compilation.GetTypeByMetadataName("MessagePack.MessagePackFormatterAttribute");
        _messagePackDictionaryFormatter = compilation.GetTypeByMetadataName(MessagePackDictionaryFormatterTypeName);
    }

    // Private methods

    // [assembly: MessagePackGenericFormatter(...)] of this assembly and the ones it references. Only the assembly
    // declaring a type may map it: PrecompiledMessagePackFormatterFactory looks only there at run time.
    // An invalid or conflicting mapping is ignored, and only the assembly declaring it reports it.
    private void AddDeclaredMessagePackGenericFormatters()
    {
        var attributeType = _compilation.GetTypeByMetadataName(MessagePackGenericFormatterAttributeTypeName);
        var formatterInterface = _compilation.GetTypeByMetadataName("MessagePack.IMessagePackFormatter`3");
        if (attributeType is null || formatterInterface is null)
            return;

        var assemblies = new List<IAssemblySymbol> { _compilation.Assembly };
        assemblies.AddRange(_compilation.SourceModule.ReferencedAssemblySymbols);
        foreach (var assembly in assemblies) {
            var isOwnAssembly = SymbolEqualityComparer.Default.Equals(assembly, _compilation.Assembly);
            var mappings = new Dictionary<INamedTypeSymbol, (INamedTypeSymbol FormatterType, AttributeData Attribute)>(
                SymbolEqualityComparer.Default);
            var conflicts = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var attribute in assembly.GetAttributes()) {
                if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType))
                    continue;

                var type = attribute.ConstructorArguments is [{ Value: INamedTypeSymbol t }, _] ? t : null;
                var formatterType = attribute.ConstructorArguments is [_, { Value: INamedTypeSymbol f }] ? f : null;
                var error = GetMessagePackGenericFormatterError(assembly, type, formatterType, formatterInterface);
                if (error is not null) {
                    if (isOwnAssembly)
                        _diagnostics.Add(InvalidMessagePackGenericFormatter(attribute, type, formatterType, error));
                    continue;
                }

                var definition = type!.OriginalDefinition;
                var formatterDefinition = formatterType!.OriginalDefinition;
                if (!mappings.TryGetValue(definition, out var mapping))
                    mappings[definition] = (formatterDefinition, attribute);
                else if (!SymbolEqualityComparer.Default.Equals(mapping.FormatterType, formatterDefinition))
                    conflicts.Add(definition);
            }
            foreach (var pair in mappings) {
                var definition = pair.Key;
                var (formatterType, attribute) = pair.Value;
                if (conflicts.Contains(definition)) {
                    if (isOwnAssembly)
                        _diagnostics.Add(InvalidMessagePackGenericFormatter(attribute, definition, formatterType,
                            "another [MessagePackGenericFormatter] maps it to a different formatter"));
                    continue;
                }
                // ActualLab's own table takes precedence
                if (_messagePackGenericFormatters.ContainsKey(definition))
                    continue;

                _messagePackGenericFormatters[definition] = formatterType;
                _declaredMessagePackGenericTypes.Add(definition);
            }
        }
    }

    private string? GetMessagePackGenericFormatterError(
        IAssemblySymbol assembly,
        INamedTypeSymbol? type,
        INamedTypeSymbol? formatterType,
        INamedTypeSymbol formatterInterface)
    {
        if (type is not { IsUnboundGenericType: true } || formatterType is not { IsUnboundGenericType: true })
            return "both must be generic type definitions, e.g. typeof(Box<>)";

        var definition = type.OriginalDefinition;
        var formatter = formatterType.OriginalDefinition;
        if (!SymbolEqualityComparer.Default.Equals(definition.ContainingAssembly, assembly))
            return "only the assembly declaring a type can map it";
        if (formatter.Arity != definition.Arity + 2)
            return "the formatter must be generic over TWriteBuffer, TReadBuffer and the type's own type arguments";
        if (IsNestedInGenericType(definition) || IsNestedInGenericType(formatter))
            return "neither type can be nested in a generic type";
        if (formatter.IsAbstract || !formatter.InstanceConstructors.Any(
            c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public))
            return "the formatter must be a non-abstract class with a public parameterless constructor";
        if (!IsPublic(formatter))
            return "the formatter must be public: the assemblies using the type create it";

        var valueType = definition.Construct(formatter.TypeParameters.Skip(2).ToArray<ITypeSymbol>());
        var isFormatter = formatter.AllInterfaces.Any(i
            => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, formatterInterface)
            && SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], formatter.TypeParameters[0])
            && SymbolEqualityComparer.Default.Equals(i.TypeArguments[1], formatter.TypeParameters[1])
            && SymbolEqualityComparer.Default.Equals(i.TypeArguments[2], valueType));
        return isFormatter
            ? null
            : "the formatter must implement "
            + $"IMessagePackFormatter<TWriteBuffer, TReadBuffer, {valueType.ToDisplayString()}>";
    }

    private static bool IsNestedInGenericType(INamedTypeSymbol type)
    {
        for (var t = type.ContainingType; t is not null; t = t.ContainingType)
            if (t.IsGenericType)
                return true;

        return false;
    }

    private static bool IsPublic(INamedTypeSymbol type)
    {
        for (var t = type; t is not null; t = t.ContainingType)
            if (t.DeclaredAccessibility != Accessibility.Public)
                return false;

        return true;
    }

    private void CollectDeclaredTypes(INamespaceSymbol ns)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        foreach (var member in ns.GetMembers()) {
            if (member is INamespaceSymbol childNamespace)
                CollectDeclaredTypes(childNamespace);
            else if (member is INamedTypeSymbol type)
                CollectDeclaredType(type);
        }
    }

    private void CollectDeclaredType(INamedTypeSymbol type)
    {
        foreach (var nestedType in type.GetTypeMembers())
            CollectDeclaredType(nestedType);
        CollectSystemJsonDeclaration(type);

        Visit(type.BaseType, 0);
        foreach (var @interface in type.Interfaces)
            Visit(@interface, 0);
        // What gets serialized: the signatures other code can call (RPC services are among them),
        // and the data members of serializable types - not the private state of everything else
        foreach (var member in type.GetMembers())
            if (member is IMethodSymbol method && IsCallableFromOutside(method))
                VisitMember(method, 0);
        if (IsSerializable(type))
            VisitDataMembers(type, 0);
    }

    // Serializers also get their types as type arguments of generic calls, e.g. Kvas.Get<Box<bool>>(key)
    // or a state factory's NewStored<Box<bool>>(...), where no signature or data member names them.
    // Razor components' code isn't here: generators don't see each other's output.
    private void CollectCalledMethodTypeArguments()
    {
        foreach (var syntaxTree in _compilation.SyntaxTrees) {
            _cancellationToken.ThrowIfCancellationRequested();
            var semanticModel = _compilation.GetSemanticModel(syntaxTree);
            var root = syntaxTree.GetRoot(_cancellationToken);
            // GenericNameSyntax catches method groups, InvocationExpressionSyntax the inferred type arguments
            foreach (var node in root.DescendantNodes()) {
                if (node is not (InvocationExpressionSyntax or GenericNameSyntax))
                    continue;

                if (semanticModel.GetSymbolInfo(node, _cancellationToken).Symbol
                    is not IMethodSymbol { IsGenericMethod: true } method)
                    continue;

                foreach (var typeArgument in method.TypeArguments)
                    Visit(typeArgument, 0);
            }
        }
    }

    private static bool IsCallableFromOutside(IMethodSymbol method)
        => method.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected
            or Accessibility.ProtectedOrInternal or Accessibility.Internal
            && method.MethodKind is MethodKind.Ordinary or MethodKind.Constructor;

    private void VisitDataMembers(INamedTypeSymbol type, int depth)
    {
        foreach (var member in type.GetMembers())
            if (member is IFieldSymbol { IsStatic: false } or IPropertySymbol { IsStatic: false })
                VisitMember(member, depth);
    }

    private void VisitMember(ISymbol member, int depth)
    {
        switch (member) {
        case IFieldSymbol field:
            Visit(field.Type, depth);
            break;
        case IPropertySymbol property:
            Visit(property.Type, depth);
            foreach (var parameter in property.Parameters)
                Visit(parameter.Type, depth);
            break;
        case IMethodSymbol method:
            Visit(method.ReturnType, depth);
            foreach (var parameter in method.Parameters)
                Visit(parameter.Type, depth);
            break;
        }
    }

    private void Visit(ITypeSymbol? type, int depth)
    {
        if (type is null)
            return;

        var isFirstVisit = !_visitedTypes.ContainsKey(type);
        if (!TryVisit(_visitedTypes, type, depth))
            return;

        _cancellationToken.ThrowIfCancellationRequested();
        switch (type) {
        case IArrayTypeSymbol arrayType:
            Visit(arrayType.ElementType, depth + 1);
            if (isFirstVisit && !ContainsTypeParameters(arrayType) && IsRootable(arrayType))
                _closedTypes.Add(arrayType);
            break;
        case INamedTypeSymbol namedType:
            Visit(namedType.ContainingType, depth + 1);
            if (namedType.IsGenericType) {
                foreach (var typeArgument in namedType.TypeArguments)
                    Visit(typeArgument, depth + 1);
                if (isFirstVisit && !ContainsTypeParameters(namedType) && IsRootable(namedType))
                    _closedTypes.Add(namedType);
                // RpcStream<T> sends its items in ArgumentList<long, T[]> batches
                if (SymbolEqualityComparer.Default.Equals(namedType.OriginalDefinition, _rpcStreamType))
                    Visit(_compilation.CreateArrayTypeSymbol(namedType.TypeArguments[0]), depth + 1);
            }
            // MessagePack closes EnumFormatterFactory<T> for an enum with MakeGenericType
            else if (namedType.TypeKind == TypeKind.Enum
                && isFirstVisit && !ContainsTypeParameters(namedType) && IsRootable(namedType))
                _closedTypes.Add(namedType);
            // The members of a closed generic serializable type, or of one declared elsewhere,
            // may use closed generic types this assembly's declarations don't
            var isForeign = !SymbolEqualityComparer.Default.Equals(namedType.ContainingAssembly, _compilation.Assembly);
            if ((isForeign || namedType.IsGenericType) && IsSerializable(namedType))
                VisitDataMembers(namedType, depth + 1);
            break;
        }
    }

    private bool IsSerializable(INamedTypeSymbol type)
        => HasAttribute(type.OriginalDefinition, _messagePackObjectAttribute)
            || HasAttribute(type.OriginalDefinition, _dataContractAttribute);

    // Generated code can root only well-formed types: not dynamic, pointers, types another generator
    // produces (error types here) or file-local ones
    private bool IsRootable(ITypeSymbol type)
        => type switch {
            IArrayTypeSymbol arrayType => IsRootable(arrayType.ElementType),
            INamedTypeSymbol namedType => namedType.TypeKind != TypeKind.Error
                && namedType.MetadataName.IndexOf('<') < 0 // File-local types have mangled names
                && namedType.TypeArguments.All(IsRootable)
                && (namedType.ContainingType is null || IsRootable(namedType.ContainingType)),
            _ => false,
        };

    private void AddMessagePackFormatter(ITypeSymbol type)
    {
        INamedTypeSymbol? formatterType;
        ImmutableArray<ITypeSymbol> typeArguments;
        if (type is IArrayTypeSymbol { Rank: 1 } arrayType) {
            formatterType = _messagePackArrayFormatter;
            typeArguments = ImmutableArray.Create(arrayType.ElementType);
        }
        else if (type is INamedTypeSymbol { IsGenericType: true } namedType) {
            var definition = namedType.OriginalDefinition;
            if (!_messagePackGenericFormatters.TryGetValue(definition, out formatterType)) {
                // MessagePack's source generator serves the closed generic [MessagePackObject] types the assembly
                // declaring them uses, and its formatters are internal, so we can only tell what's missing
                if (HasAttribute(definition, _messagePackObjectAttribute) && !IsMessagePackSerializable(namedType))
                    _diagnostics.Add(UnservedMessagePackType(namedType));
                return;
            }
            typeArguments = namedType.TypeArguments;
        }
        else if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType
            && enumType.EnumUnderlyingType is { } underlyingType) {
            // MessagePack's source generator compiles a type-level [MessagePackFormatter] of an enum itself
            if (HasAttribute(enumType, _messagePackFormatterAttribute))
                return;

            _messagePackEnumFormatters.TryGetValue(underlyingType.SpecialType, out formatterType);
            typeArguments = ImmutableArray.Create<ITypeSymbol>(enumType);
        }
        else
            return;

        if (formatterType is null || !IsAccessible(type))
            return;
        // MessagePack's built-in formatters serve these without MakeGenericType,
        // and some in a format of their own: e.g. byte[] is binary, not an array
        if (typeArguments is [{ SpecialType: not SpecialType.None }] && IsMessagePackFormatter(formatterType))
            return;

        var valueTypeName = type.ToGlobalName();
        var formatterName = GetDefinitionName(formatterType);
        var typeArgumentNames = typeArguments.Select(t => t.ToGlobalName()).ToList();
        var hasComparerArgument = SymbolEqualityComparer.Default.Equals(formatterType, _messagePackDictionaryFormatter);
        _messagePackFormatters[valueTypeName] = new MessagePackFormatterEntry(
            valueTypeName,
            $"{formatterName}<TWriteBuffer, TReadBuffer, {string.Join(", ", typeArgumentNames)}>",
            $"{formatterName}<{new string(',', formatterType.Arity - 1)}>",
            typeArgumentNames,
            hasComparerArgument,
            type is INamedTypeSymbol namedValueType
                && _declaredMessagePackGenericTypes.Contains(namedValueType.OriginalDefinition));
    }

    // The name of a generic type definition without its type arguments; its containing types aren't generic
    private static string GetDefinitionName(INamedTypeSymbol type)
        => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat
            .WithGenericsOptions(SymbolDisplayGenericsOptions.None));

    private static bool IsMessagePackFormatter(INamedTypeSymbol formatterType)
        => formatterType.ContainingNamespace.ToDisplayString().StartsWith("MessagePack.", StringComparison.Ordinal);

    private bool IsMessagePackSerializable(INamedTypeSymbol type)
    {
        var assembly = type.OriginalDefinition.ContainingAssembly;
        if (!_messagePackSerializableTypes.TryGetValue(assembly, out var types)) {
            types = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            if (_messagePackSerializableAttribute is not null)
                CollectMessagePackSerializableTypes(assembly.GlobalNamespace, types);
            _messagePackSerializableTypes[assembly] = types;
        }
        return types.Contains(type);
    }

    private void CollectMessagePackSerializableTypes(INamespaceOrTypeSymbol container, HashSet<ITypeSymbol> types)
    {
        foreach (var member in container.GetMembers()) {
            if (member is not INamespaceOrTypeSymbol child)
                continue;

            if (child is INamedTypeSymbol namedType)
                foreach (var attribute in namedType.GetAttributes())
                    if (attribute.AttributeClass is { } attributeClass
                        && IsOrDerivesFrom(attributeClass, _messagePackSerializableAttribute!)
                        && GetMessagePackSerializableType(attribute) is { } serializableType)
                        types.Add(serializableType);
            CollectMessagePackSerializableTypes(child, types);
        }
    }

    // [MessagePackSerializable(typeof(T))] or [MessagePackSerializable<T>]
    private static ITypeSymbol? GetMessagePackSerializableType(AttributeData attribute)
        => attribute.ConstructorArguments is [{ Value: ITypeSymbol type }]
            ? type
            : attribute.AttributeClass is { IsGenericType: true, TypeArguments: [var typeArgument] }
                ? typeArgument
                : null;

    private static bool IsOrDerivesFrom(INamedTypeSymbol type, INamedTypeSymbol baseType)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, baseType))
                return true;

        return false;
    }

    private void AddKeep(INamedTypeSymbol type, SortedSet<string> statements)
    {
        if (IsAccessible(type))
            statements.Add($"{CodeKeeperTypeName}.Keep<{type.ToGlobalName()}>();");
        else
            statements.Add($"{CodeKeeperTypeName}.Keep(\"{GetReflectionName(type, qualify: true)}\");");
    }

    // Whether the generated code can name the type: [Obsolete(error: true)] ones are rooted by name instead
    private bool IsAccessible(ITypeSymbol type)
        => type switch {
            IArrayTypeSymbol arrayType => IsAccessible(arrayType.ElementType),
            INamedTypeSymbol namedType
                => _compilation.IsSymbolAccessibleWithin(namedType.OriginalDefinition, _compilation.Assembly)
                && GetAttribute(namedType.OriginalDefinition, _obsoleteAttribute)?.ConstructorArguments
                    is not [_, { Value: true }]
                && namedType.TypeArguments.All(IsAccessible)
                && (namedType.ContainingType is null || IsAccessible(namedType.ContainingType)),
            _ => false,
        };

    private static bool HasAttribute(ISymbol symbol, INamedTypeSymbol? attributeType)
        => GetAttribute(symbol, attributeType) is not null;

    private static AttributeData? GetAttribute(ISymbol symbol, INamedTypeSymbol? attributeType)
        => attributeType is null
            ? null
            : symbol.GetAttributes()
                .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attributeType));

    private static bool ContainsTypeParameters(ITypeSymbol type)
        => type switch {
            ITypeParameterSymbol => true,
            IArrayTypeSymbol arrayType => ContainsTypeParameters(arrayType.ElementType),
            INamedTypeSymbol namedType => namedType.TypeArguments.Any(ContainsTypeParameters)
                || (namedType.ContainingType is { } containingType && ContainsTypeParameters(containingType)),
            _ => false,
        };

    private static string GetReflectionName(ITypeSymbol type, bool qualify)
    {
        string name;
        IAssemblySymbol? assembly;
        if (type is IArrayTypeSymbol arrayType) {
            name = GetReflectionName(arrayType.ElementType, qualify: false)
                + "[" + new string(',', arrayType.Rank - 1) + "]";
            assembly = GetElementType(arrayType).ContainingAssembly;
        }
        else {
            var namedType = (INamedTypeSymbol)type;
            var typeNames = new Stack<string>();
            var typeArguments = new List<ITypeSymbol>();
            for (var t = namedType; t is not null; t = t.ContainingType) {
                typeNames.Push(t.MetadataName);
                typeArguments.InsertRange(0, t.TypeArguments);
            }
            var ns = namedType.ContainingNamespace.IsGlobalNamespace
                ? ""
                : namedType.ContainingNamespace.ToDisplayString() + ".";
            name = ns + string.Join("+", typeNames) + GetTypeArgumentsReflectionName(typeArguments);
            assembly = namedType.ContainingAssembly;
        }
        // Reference assembly names are fine here: the trimmer follows their type forwarders
        return qualify && assembly is not null
            ? $"{name}, {assembly.Name}"
            : name;
    }

    private static string GetTypeArgumentsReflectionName(IReadOnlyCollection<ITypeSymbol> typeArguments)
        => typeArguments.Count == 0
            ? ""
            : "[" + string.Join(",", typeArguments.Select(a => $"[{GetReflectionName(a, qualify: true)}]")) + "]";

    private static ITypeSymbol GetElementType(IArrayTypeSymbol arrayType)
    {
        ITypeSymbol type = arrayType;
        while (type is IArrayTypeSymbol a)
            type = a.ElementType;
        return type;
    }

    private static string BuildSource(
        List<string> assemblyAttributes,
        SortedSet<string> statements,
        List<MessagePackFormatterEntry> messagePackFormatters)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("#nullable enable");
        // CS0612, CS0618: a rooted formatter or converter may be obsolete
        sb.AppendLine("#pragma warning disable CA2255, CS0612, CS0618");
        sb.AppendLine();
        foreach (var attribute in assemblyAttributes)
            sb.AppendLine(attribute);
        if (assemblyAttributes.Count != 0)
            sb.AppendLine();
        if (statements.Count != 0)
            AppendRoots(sb, statements);
        if (messagePackFormatters.Count != 0) {
            if (statements.Count != 0)
                sb.AppendLine();
            AppendMessagePackFormatterFactory(sb, messagePackFormatters);
        }
        return sb.ToString();
    }

    private static void AppendRoots(StringBuilder sb, SortedSet<string> statements)
    {
        sb.AppendLine($"internal static class {RootsTypeName}");
        sb.AppendLine("{");
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        // Like CodeKeeper's own: the roots are never executed, they only make the compiler keep the code
        foreach (var (category, id) in new[] { ("Trimming", "IL2026"), ("AOT", "IL3050") })
            sb.AppendLine("    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("
                + $"\"{category}\", \"{id}\", Justification = \"The roots only keep the code\")]");
        sb.AppendLine("    internal static void Initialize()");
        sb.AppendLine("    {");
        sb.AppendLine($"        if (!{CodeKeeperTypeName}.AlwaysFalse)");
        sb.AppendLine("            return;");
        sb.AppendLine();
        foreach (var statement in statements)
            sb.AppendLine("        " + statement);
        sb.AppendLine("    }");
        sb.AppendLine("}");
    }

    // MessagePack serves the closed generic types registered in SourceGeneratedFormatterFactory without
    // MakeGenericType, so this factory creates their formatters with plain constructor calls.
    // The uses of mapped types go to PrecompiledMessagePackFormatterFactory too: RegisterHarvested never replaces
    // the formatter MessagePack registers for a generic [MessagePackObject] type, which has another layout.
    private static void AppendMessagePackFormatterFactory(
        StringBuilder sb,
        List<MessagePackFormatterEntry> formatters)
    {
        const string typeType = "global::System.Type";
        sb.AppendLine($"internal sealed class {MessagePackFactoryTypeName}");
        sb.AppendLine("    : global::MessagePack.MessagePackFormatterFactory");
        sb.AppendLine("{");
        sb.AppendLine($"    public static readonly {MessagePackFactoryTypeName} Instance = new();");
        sb.AppendLine();
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");
        sb.AppendLine("        var factory = global::MessagePack.SourceGeneratedFormatterFactory.Instance;");
        foreach (var formatter in formatters) {
            sb.AppendLine($"        factory.RegisterHarvested<{formatter.ValueTypeName}>(Instance);");
            if (formatter.IsDeclared)
                sb.AppendLine($"        global::{PrecompiledMessagePackFactoryTypeName}"
                    + $".Register<{formatter.ValueTypeName}>(Instance);");
        }
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("#if NET9_0_OR_GREATER");
        sb.AppendLine($"    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>({typeType} type)");
        sb.AppendLine("    {");
        foreach (var formatter in formatters) {
            sb.AppendLine($"        if (type == typeof({formatter.ValueTypeName}))");
            var arguments = formatter.HasComparerArgument ? "null" : "";
            sb.AppendLine($"            return new {formatter.ClosedFormatterName}({arguments});");
        }
        sb.AppendLine("        return null;");
        sb.AppendLine("    }");
        sb.AppendLine("#endif");
        sb.AppendLine();
        var suppressions = new[] {
            ("Trimming", "IL2055"), ("Trimming", "IL2070"), ("Trimming", "IL2071"), ("Trimming", "IL2072"),
            ("AOT", "IL3050"),
        };
        foreach (var (category, id) in suppressions)
            sb.AppendLine("    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("
                + $"\"{category}\", \"{id}\", "
                + "Justification = \"The formatters of the registered types are preserved\")]");
        sb.AppendLine("    public override object? CreateFormatter(");
        sb.AppendLine($"        {typeType} writeBufferType, {typeType} readBufferType, {typeType} valueType)");
        sb.AppendLine("    {");
        foreach (var formatter in formatters) {
            var typeArguments = string.Concat(formatter.TypeArgumentNames.Select(t => $", typeof({t})"));
            sb.AppendLine($"        if (valueType == typeof({formatter.ValueTypeName}))");
            sb.AppendLine("            return global::System.Activator.CreateInstance(");
            sb.AppendLine($"                typeof({formatter.OpenFormatterName})");
            sb.AppendLine($"                .MakeGenericType(writeBufferType, readBufferType{typeArguments})"
                + (formatter.HasComparerArgument ? ", new object?[] { null });" : ");"));
        }
        sb.AppendLine("        return null;");
        sb.AppendLine("    }");
        sb.AppendLine("}");
    }

    // Nested types

    private sealed record MessagePackFormatterEntry(
        string ValueTypeName,
        string ClosedFormatterName,
        string OpenFormatterName,
        List<string> TypeArgumentNames,
        bool HasComparerArgument,
        bool IsDeclared);
}
