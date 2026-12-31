using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace ActualLab.Generators;
using static GenerationHelpers;

/// <summary>
/// Generates a proxy class for a single type declaration, producing interceptor-based
/// method overrides and module initializer registration code.
/// </summary>
public class ProxyTypeGenerator
{
    private static readonly SyntaxTrivia[] PragmaDisableTrivia = new [] {
        "CS0618", // Obsolete member access
        "CS0672", // Obsolete member access
        "CS1591", // No XML comment
    }.Select(x => Trivia(
        PragmaWarningDirectiveTrivia(Token(SyntaxKind.DisableKeyword), true)
            .WithErrorCodes(SingletonSeparatedList<ExpressionSyntax>(IdentifierName(x)))))
    .ToArray();

    private static readonly AttributeListSyntax[] UnconditionalSuppressMessageAttributes = new [] {
        "IL2026", // Using member 'M' which has 'RequiresUnreferencedCodeAttribute' can break functionality when trimming application code. The type might be removed.
        "IL2072", // [DynamicallyAccessedMembers] attribute(s) don't match...
        "IL2092", // [DynamicallyAccessedMembers] attribute(s) don't match...
        "IL2111", // Member is accessed via reflection
        "IL3050", // AOT analysis warning IL3050: member 'M': Using member 'M1' which has 'RequiresDynamicCodeAttribute' can break functionality when AOT compiling.
    }.Select(x => AttributeList(SingletonSeparatedList(Attribute(
        QualifiedName(
            QualifiedName(
                QualifiedName(
                    IdentifierName("System"),
                    IdentifierName("Diagnostics")),
                IdentifierName("CodeAnalysis")),
            IdentifierName("UnconditionalSuppressMessage")))
        .WithArgumentList(
            AttributeArgumentList(
                SeparatedList<AttributeArgumentSyntax>(
                    new SyntaxNodeOrToken[]{
                        AttributeArgument(LiteralExpression(
                            SyntaxKind.StringLiteralExpression,
                            Literal("Trimming"))),
                        Token(SyntaxKind.CommaToken),
                        AttributeArgument(LiteralExpression(
                            SyntaxKind.StringLiteralExpression,
                            Literal(x))),
                        Token(SyntaxKind.CommaToken),
                        AttributeArgument(LiteralExpression(
                            SyntaxKind.StringLiteralExpression,
                            Literal("Proxy code")))
                        .WithNameEquals(NameEquals(IdentifierName("Justification")))
                    })))))
        .SuppressForForNet472()
    ).ToArray();

    private SourceProductionContext Context { get; }
    private SemanticModel SemanticModel { get; }
    private TypeDeclarationSyntax TypeDef { get; }
    private TypeSyntax TypeRef { get; } = null!;
    private INamedTypeSymbol TypeSymbol { get; } = null!;
    private NameSyntax NamespaceRef { get; } = null!;
    private ClassDeclarationSyntax? ClassDef { get; }
    private InterfaceDeclarationSyntax? InterfaceDef { get; }
    private bool IsInGenericContext { get; }
    private bool IsInterfaceProxy => InterfaceDef is not null;
    private bool IsFullProxy { get; }
    private bool IsAsyncOnlyProxy => !IsFullProxy;

    private string ProxyTypeName { get; } = "";
    private ClassDeclarationSyntax ProxyDef { get; } = null!;
    private TypeSyntax ProxyRef { get; } = null!;
    private ExpressionSyntax ProxyExpression { get; } = null!;
    private List<MemberDeclarationSyntax> StaticFields { get; } = new();
    private List<MemberDeclarationSyntax> Fields { get; } = new();
    private List<MemberDeclarationSyntax> Properties { get; } = new();
    private List<MemberDeclarationSyntax> Constructors { get; } = new();
    private List<MemberDeclarationSyntax> Methods { get; } = new();
    private List<StatementSyntax> KeepCodeMethodStatements { get; } = new();

    public string GeneratedCode { get; } = "";
    // E.g. "global::Demo.ActualLabProxies.ServiceProxy.KeepCode"; null for a proxy in a generic context
    public string? KeepCodeMethodRef { get; }

    public ProxyTypeGenerator(SourceProductionContext context, SemanticModel semanticModel, TypeDeclarationSyntax typeDef)
    {
        Context = context;
        SemanticModel = semanticModel;
        TypeDef = typeDef;
        if (SemanticModel.GetDeclaredSymbol(TypeDef) is not { } typeSymbol)
            return;

        TypeRef = typeSymbol.ToTypeRef();
        TypeSymbol = typeSymbol;
        NamespaceRef = typeSymbol.ContainingNamespace.IsGlobalNamespace
            ? IdentifierName("")
            : ParseName(typeSymbol.ContainingNamespace.ToDisplayString());
        ClassDef = TypeDef as ClassDeclarationSyntax;
        InterfaceDef = TypeDef as InterfaceDeclarationSyntax;
        IsInGenericContext = GetContainingTypesAndSelf(typeSymbol).Any(t => t.Arity != 0);
        IsFullProxy = typeSymbol.AllInterfaces.Any(t => Equals(t.ToFullName(), RequiresFullProxyInterfaceName));
        WriteDebug?.Invoke($"{TypeSymbol.ToFullName()}: {(IsFullProxy ? "full" : "async")} proxy");

        ProxyTypeName = TypeDef.Identifier.Text + ProxyClassSuffix;
        var baseTypes = new List<TypeSyntax>() { TypeRef, ProxyInterfaceTypeName };
        if (IsInterfaceProxy)
            baseTypes.Insert(0, InterfaceProxyBaseTypeName);

        SyntaxToken accessibilityModifier;
        if (typeSymbol.DeclaredAccessibility == Accessibility.Public)
            accessibilityModifier = Token(SyntaxKind.PublicKeyword);
        else if (typeSymbol.DeclaredAccessibility == Accessibility.Internal)
            accessibilityModifier = Token(SyntaxKind.InternalKeyword);
        else
            return;

        ProxyDef = ClassDeclaration(ProxyTypeName)
            .AddModifiers(accessibilityModifier, Token(SyntaxKind.SealedKeyword))
            .WithTypeParameterList(TypeDef.TypeParameterList)
            .WithBaseList(BaseList(CommaSeparatedList(
                baseTypes.Select(t => (BaseTypeSyntax)SimpleBaseType(t)).ToArray())))
            .WithConstraintClauses(TypeDef.ConstraintClauses);
        ProxyRef = TypeDef.TypeParameterList is { Parameters.Count: > 0 }
            ? GenericName(Identifier(ProxyTypeName), TypeArgumentList(CommaSeparatedList<TypeSyntax>(
                TypeDef.TypeParameterList?.Parameters.Select(x => IdentifierName(x.Identifier.Text)) ?? [])))
            : IdentifierName(ProxyTypeName);
        // Method parameters can't hide a fully qualified name
        var proxyContainerNames = GetContainingTypesAndSelf(typeSymbol).Skip(1).Reverse()
            .Select(t => t.Arity == 0
                ? t.Name
                : $"{t.Name}<{string.Join(", ", t.TypeParameters.Select(p => p.Name))}>");
        var proxyPath = string.Join(".", proxyContainerNames
            .Prepend(ProxyNamespaceSuffix)
            .Append(ProxyRef.NormalizeWhitespace().ToString()));
        ProxyExpression = ParseExpression(typeSymbol.ContainingNamespace.IsGlobalNamespace
            ? $"global::{proxyPath}"
            : $"global::{NamespaceRef}.{proxyPath}");

        KeepCodeMethodStatements.Add(ExpressionStatement(
            InvocationExpression(
                MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    ProxyCodeKeeperTypeName,
                    CodeKeeperKeepProxyGenericMethodName.WithTypeArgumentList(
                        TypeArgumentList(CommaSeparatedList(TypeRef, ProxyRef)))))));

        var proxyMethods = GetProxyMethods().ToArray();
        if (!ValidateProxyMembers(proxyMethods.Select(x => x.Method)))
            return;

        if (!AddClassConstructors()) {
            WriteDebug?.Invoke($"[- Type] No constructors: {typeSymbol}");
            return; // No public constructors
        }
        AddProxyMethods(proxyMethods);
        AddProxyInterfaceImplementation(); // Must be the last one
        AddKeepCodeMethod();

        ProxyDef = ProxyDef
            .WithMembers(List(
                StaticFields
                .Concat(Fields)
                .Concat(Properties)
                .Concat(Constructors)
                .Concat(Methods)))
            .WithLeadingTrivia(PragmaDisableTrivia)
            .WithAttributeLists(List(UnconditionalSuppressMessageAttributes))
            .NormalizeWhitespace();
        // WriteDebug?.Invoke(ProxyDef.ToString());

        var proxyNamespaceRef = (NameSyntax)(NamespaceRef.GetText().ToString().Length == 0
            ? IdentifierName(ProxyNamespaceSuffix)
            : QualifiedName(NamespaceRef, IdentifierName(ProxyNamespaceSuffix)));
        MemberDeclarationSyntax proxyMember = ProxyDef;
        for (var containingType = TypeSymbol.ContainingType;
             containingType is not null;
             containingType = containingType.ContainingType)
            proxyMember = CreateProxyContainer(containingType, proxyMember);
        var proxyNamespaceDef = FileScopedNamespaceDeclaration(proxyNamespaceRef)
            .AddMembers(proxyMember);
        if (!IsInGenericContext) {
            var typeNames = GetContainingTypesAndSelf(TypeSymbol).Skip(1).Select(t => t.Name).Reverse()
                .Append(ProxyTypeName);
            KeepCodeMethodRef = $"global::{proxyNamespaceRef}.{string.Join(".", typeNames)}.{KeepCodeMethodName}";
        }

        // Building Compilation unit
        var syntaxRoot = SemanticModel.SyntaxTree.GetRoot();
        var usingDirectives = syntaxRoot.ChildNodes()
            .OfType<UsingDirectiveSyntax>()
            .Select(d => d.WithoutTrivia()) // Removes #ifdef, etc.
            .ToArray();
        var unit = CompilationUnit()
            .AddUsings(usingDirectives)
            .AddMembers(proxyNamespaceDef)
            .NormalizeWhitespace();

        GeneratedCode = $"""
            // <auto-generated/>
            #nullable enable
            #nullable disable warnings

            {unit.ToString()}
            """;
    }

    private static IEnumerable<INamedTypeSymbol> GetContainingTypesAndSelf(INamedTypeSymbol typeSymbol)
    {
        for (var type = typeSymbol; type is not null; type = type.ContainingType)
            yield return type;
    }

    private static ClassDeclarationSyntax CreateProxyContainer(
        INamedTypeSymbol typeSymbol,
        MemberDeclarationSyntax member)
    {
        var accessibilityModifier = typeSymbol.DeclaredAccessibility == Accessibility.Public
            ? Token(SyntaxKind.PublicKeyword)
            : Token(SyntaxKind.InternalKeyword);
        var typeParameters = typeSymbol.TypeParameters
            .Select(p => TypeParameter(Identifier(p.Name)))
            .ToArray();
        return ClassDeclaration(Identifier(typeSymbol.Name))
            .AddModifiers(
                accessibilityModifier,
                Token(SyntaxKind.StaticKeyword),
                Token(SyntaxKind.PartialKeyword))
            .WithTypeParameterList(typeParameters.Length == 0
                ? null
                : TypeParameterList(CommaSeparatedList(typeParameters)))
            .WithConstraintClauses(GetConstraintClauses(typeSymbol))
            .AddMembers(member);
    }

    private static SyntaxList<TypeParameterConstraintClauseSyntax> GetConstraintClauses(INamedTypeSymbol typeSymbol)
    {
        var clauses = new List<TypeParameterConstraintClauseSyntax>();
        foreach (var typeParameter in typeSymbol.TypeParameters) {
            var constraints = new List<TypeParameterConstraintSyntax>();
            if (typeParameter.HasUnmanagedTypeConstraint)
                constraints.Add(TypeConstraint(IdentifierName("unmanaged")));
            else if (typeParameter.HasValueTypeConstraint)
                constraints.Add(ClassOrStructConstraint(SyntaxKind.StructConstraint));
            else if (typeParameter.HasReferenceTypeConstraint)
                constraints.Add(ClassOrStructConstraint(SyntaxKind.ClassConstraint));
            else if (typeParameter.HasNotNullConstraint)
                constraints.Add(TypeConstraint(IdentifierName("notnull")));
            constraints.AddRange(typeParameter.ConstraintTypes.Select(t => TypeConstraint(t.ToTypeRef())));
            if (typeParameter.HasConstructorConstraint)
                constraints.Add(ConstructorConstraint());
            if (constraints.Count != 0)
                clauses.Add(TypeParameterConstraintClause(IdentifierName(typeParameter.Name))
                    .WithConstraints(CommaSeparatedList(constraints)));
        }
        return List(clauses);
    }

    private bool AddClassConstructors()
    {
        List<IMethodSymbol?> constructors = TypeSymbol.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.MethodKind == MethodKind.Constructor && m.DeclaredAccessibility.HasFlag(Accessibility.Public))
            .ToList()!;
        if (constructors.Count == 0) {
            if (ClassDef is not null)
                return false;

            constructors = [null];
        }

        foreach (var ctor in constructors) {
            if (ctor is not null) {
                var parameters = ctor.Parameters
                    .Select(p => Parameter(Identifier(p.Name)).WithType(p.Type.ToTypeRef()))
                    .ToArray();
                var arguments = ctor.Parameters
                    .Select(p => Argument(IdentifierName(p.Name)))
                    .ToArray();
                Constructors.Add(
                    ConstructorDeclaration(Identifier(ProxyTypeName))
                        .WithModifiers(TokenList(Token(SyntaxKind.PublicKeyword)))
                        .WithParameterList(ParameterList(CommaSeparatedList(parameters)))
                        .WithInitializer(
                            ConstructorInitializer(SyntaxKind.BaseConstructorInitializer,
                                ArgumentList(SeparatedList(arguments))))
                        .WithBody(Block()));
            }

            var defaultArguments = ctor?.Parameters
                .Select(p => Argument(
                    PostfixUnaryExpression(
                        SyntaxKind.SuppressNullableWarningExpression,
                        DefaultExpression(p.Type.ToTypeRef()))))
                .ToArray() ?? [];
            var keepProxyTypeExpression =
                InvocationExpression(
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        CodeKeeperTypeName,
                        CodeKeeperKeepMethodName.WithTypeArgumentList(
                            TypeArgumentList(SingletonSeparatedList<TypeSyntax>(ProxyRef)))));
            KeepCodeMethodStatements.Add(ExpressionStatement(keepProxyTypeExpression));
        }
        return true;
    }

    private void AddProxyMethods(
        IReadOnlyCollection<(IMethodSymbol Method, IdentifierNameSyntax? UnwrappedReturnType)> proxyMethods)
    {
        var typeRef = TypeRef;
        var methodInfoExpressions = new List<ExpressionSyntax>();
        var methodIndex = 0;
        foreach (var (method, unwrappedReturnType) in proxyMethods) {
            var methodTypeRef = IsInterfaceProxy ? method.ContainingType.ToTypeRef() : typeRef;
            var modifiers = GetAccessibilityModifiers(method);
            if (!IsInterfaceProxy)
                modifiers = modifiers.Add(Token(SyntaxKind.OverrideKeyword));

            var returnType = method.ReturnType.ToTypeRef();
            var returnTypeIsVoid = returnType.IsVoid();
            var parameters = ParameterList(CommaSeparatedList(
                method.Parameters.Select(p =>
                    Parameter(Identifier(p.Name))
                        .WithType(p.Type.ToTypeRef()))));

            // __methodTable slot: the position of this expression is the method's slot index
            methodInfoExpressions.Add(GetMethodInfoExpression(methodTypeRef, method, parameters));

            // __cachedInterceptedN field
            var cachedInterceptedFieldName = "__cachedIntercepted" + methodIndex;
            Fields.Add(CachedInterceptedFieldDef(Identifier(cachedInterceptedFieldName), returnType));

            // __handlerN field
            var handlerFieldName = IdentifierName("__handler" + methodIndex);
            Fields.Add(PrivateFieldDef(NullableType(HandlerFuncTypeName), handlerFieldName.Identifier));

            // Method body
            var interceptedVarName = GetLocalName("intercepted", method);
            var invocationVarName = GetLocalName("invocation", method);
            var handlerVarName = GetLocalName("handler", method);
            var methodIndexLiteral = LiteralExpression(
                SyntaxKind.NumericLiteralExpression, Literal(methodIndex));
            var argumentList = CreateArgumentList(
                method.Parameters
                    .Select(p => Argument(IdentifierName(p.Name)))
                    .ToArray());
            var getHandlerExpression = BinaryExpression(
                SyntaxKind.CoalesceExpression,
                ThisMember(handlerFieldName),
                InvocationExpression(
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        InterceptorBindingTypeName,
                        GetAndCacheHandlerMethodName))
                    .WithArgumentList(ArgumentList(CommaSeparatedList(
                        Argument(ThisMember(handlerFieldName)).WithRefKindKeyword(Token(SyntaxKind.RefKeyword)),
                        Argument(ThisMember(BindingFieldName)),
                        Argument(invocationVarName)))));
            var invokeHandlerExpression = InvocationExpression(
                MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    handlerVarName,
                    InvokeMethodName))
                .WithArgumentList(ArgumentList(SingletonSeparatedList(Argument(invocationVarName))));
            var invokeInterceptedExpression = InvocationExpression(
                MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    interceptedVarName,
                    InvokeMethodName))
                .WithArgumentList(ArgumentList(SingletonSeparatedList(Argument(
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        invocationVarName,
                        InvocationArgumentsPropertyName)))));
            var body = Block(
                VarStatement(interceptedVarName.Identifier,
                    CoalesceAssignmentExpression(
                        ThisMember(IdentifierName(cachedInterceptedFieldName)),
                        CreateInterceptedLambda(method, parameters))),
                VarStatement(invocationVarName.Identifier,
                    NewExpression(
                        InvocationTypeName,
                        ThisExpression(),
                        MemberAccessExpression(
                            SyntaxKind.SimpleMemberAccessExpression, ProxyExpression, MethodTableFieldName),
                        methodIndexLiteral,
                        argumentList,
                        interceptedVarName)),
                VarStatement(handlerVarName.Identifier, getHandlerExpression),
                // The NoHandler marker branch calls the typed original-call delegate
                // directly, avoiding boxed results of the untyped handler shape
                IfStatement(
                    InvocationExpression(ReferenceEqualsMethodName)
                        .WithArgumentList(ArgumentList(CommaSeparatedList(
                            Argument(handlerVarName),
                            Argument(MemberAccessExpression(
                                SyntaxKind.SimpleMemberAccessExpression,
                                InterceptorBindingTypeName,
                                NoHandlerFieldName))))),
                    AlwaysReturnStatement(returnTypeIsVoid, invokeInterceptedExpression)),
                MaybeReturnStatement(
                    !returnTypeIsVoid,
                    returnTypeIsVoid
                        ? invokeHandlerExpression
                        : CastExpression(returnType, SuppressNullWarning(invokeHandlerExpression)))
            );

            Methods.Add(
                MethodDeclaration(returnType, Identifier(method.Name))
                    .WithModifiers(modifiers)
                    .WithParameterList(parameters)
                    .WithBody(body));

            // KeepCode statement for this method
            var isAsync = unwrappedReturnType is not null;
            var keepGenericMethodName = isAsync
                ? CodeKeeperKeepAsyncMethodGenericMethodName
                : CodeKeeperKeepSyncMethodGenericMethodName;
            var keepMethodTypeArguments = TypeArgumentList(CommaSeparatedList(
                new[] { unwrappedReturnType ?? (returnTypeIsVoid ? UnitTypeName : returnType) }.Concat(
                    method.Parameters.Select(p => p.Type.ToTypeRef()))));
            var keepMethodArguments = ArgumentList(CommaSeparatedList(
                Argument(LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(method.Name)))));

            var keepMethodCallExpression =
                InvocationExpression(
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        ProxyCodeKeeperTypeName,
                        keepGenericMethodName.WithTypeArgumentList(keepMethodTypeArguments)))
                .WithArgumentList(keepMethodArguments);
            KeepCodeMethodStatements.Add(ExpressionStatement(keepMethodCallExpression));
            // StaticInvokerFactory closes its generic types over the declaring type at run time,
            // and NativeAOT can do that only for the instantiations rooted here
            var keepInvokerMethodName = returnTypeIsVoid
                ? CodeKeeperKeepStaticActionInvokerGenericMethodName
                : CodeKeeperKeepStaticFuncInvokerGenericMethodName;
            var keepInvokerTypeArguments = TypeArgumentList(CommaSeparatedList(
                new[] { method.ContainingType.ToTypeRef() }
                    .Concat(returnTypeIsVoid ? Array.Empty<TypeSyntax>() : new[] { returnType })
                    .Concat(method.Parameters.Select(p => p.Type.ToTypeRef()))));
            KeepCodeMethodStatements.Add(ExpressionStatement(
                InvocationExpression(
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        ArgumentListCodeKeeperTypeName,
                        keepInvokerMethodName.WithTypeArgumentList(keepInvokerTypeArguments)))));
            methodIndex++;
        }

        // __methodTable field
        var methodsArrayExpression = methodInfoExpressions.Count == 0
            ? (ExpressionSyntax)EmptyArrayExpression(MethodInfoType)
            : ImplicitArrayCreationExpression(methodInfoExpressions.ToArray());
        StaticFields.Add(
            PrivateStaticReadonlyFieldDef(
                ProxyMethodTableTypeName,
                MethodTableFieldName.Identifier,
                NewExpression(
                    ProxyMethodTableTypeName,
                    TypeOfExpression(ProxyRef),
                    methodsArrayExpression)));
    }

    // Not a module initializer: ProxyGenerator's one calls it for every non-generic proxy of the assembly,
    // and a generic proxy's can only be called for a closed type, e.g. by the app's trimming roots
    private void AddKeepCodeMethod()
    {
        var method = MethodDeclaration(
                PredefinedType(Token(SyntaxKind.VoidKeyword)),
                Identifier(KeepCodeMethodName.Identifier.Text))
            .WithModifiers(
                TokenList(Token(SyntaxKind.PublicKeyword), Token(SyntaxKind.StaticKeyword)))
            .WithBody(Block(KeepCodeMethodStatements));
        Methods.Add(method);
    }

    private IEnumerable<(IMethodSymbol Method, IdentifierNameSyntax? UnwrappedReturnType)> GetProxyMethods()
    {
        var hierarchy = IsInterfaceProxy
            ? TypeSymbol.GetAllInterfaces(true)
            : TypeSymbol.GetAllBaseTypes(true);
        WriteDebug?.Invoke($"Hierarchy: {string.Join(", ", hierarchy.Select(t => t.ToFullName()))}");
        var processedMethods = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var effectiveMethods = new List<IMethodSymbol>();
        foreach (var type in hierarchy) {
            if (type.ToTypeRef().IsObject())
                continue;

            foreach (var (method, unwrappedReturnType) in GetDeclaredProxyMethods(type)) {
                if (processedMethods.Contains(method)
                    || effectiveMethods.Any(m => HaveCompatibleCallableSignatures(m, method))) {
                    WriteDebug?.Invoke("  [-] Already processed");
                    continue;
                }

                WriteDebug?.Invoke("  [+]");
                processedMethods.Add(method);
                effectiveMethods.Add(method);
                var overriddenMethod = method.OverriddenMethod;
                while (overriddenMethod is not null) {
                    processedMethods.Add(overriddenMethod);
                    overriddenMethod = overriddenMethod.OverriddenMethod;
                }
                yield return (method, unwrappedReturnType);
            }
        }
    }

    private bool ValidateProxyMembers(IEnumerable<IMethodSymbol> proxyMethods)
    {
        var constructors = TypeSymbol.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(m => m.MethodKind == MethodKind.Constructor && m.DeclaredAccessibility == Accessibility.Public);
        var isValid = true;
        foreach (var method in constructors.Concat(proxyMethods)) {
            if (method.MethodKind == MethodKind.Ordinary && method.Parameters.Length > MaxArgumentListItemCount) {
                Context.ReportDiagnostic(ExcessiveProxyMethodArity(method, MaxArgumentListItemCount));
                isValid = false;
            }
            foreach (var parameter in method.Parameters) {
                if (parameter.RefKind != RefKind.None) {
                    Context.ReportDiagnostic(UnsupportedProxyParameter(
                        parameter,
                        $"passing modifier '{parameter.RefKind}' is not supported"));
                    isValid = false;
                }
                if (!SyntaxFacts.IsValidIdentifier(parameter.Name)
                    || SyntaxFacts.GetKeywordKind(parameter.Name) != SyntaxKind.None) {
                    Context.ReportDiagnostic(UnsupportedProxyParameter(
                        parameter,
                        "the identifier requires escaping"));
                    isValid = false;
                }
            }
        }
        return isValid;
    }

    private IEnumerable<(IMethodSymbol Method, IdentifierNameSyntax? UnwrappedReturnType)> GetDeclaredProxyMethods(ITypeSymbol type)
    {
        foreach (var member in type.GetMembers()) {
            if (member is not IMethodSymbol method)
                continue;

            var returnTypeName = method.ReturnType.ToFullName();
            if (IsDebugOutputEnabled)
                WriteDebug?.Invoke($"- {method.Name}({method.Parameters.Length}) -> {returnTypeName}");
            if (method.MethodKind is not MethodKind.Ordinary) {
                WriteDebug?.Invoke($"  [-] Non-ordinary: {method.MethodKind}");
                continue;
            }
            if (method.IsSealed || method.IsStatic || method.IsGenericMethod) {
                WriteDebug?.Invoke("  [-] Sealed, static, or generic");
                continue;
            }
            var isAccessible = method.DeclaredAccessibility is Accessibility.Public or Accessibility.Protected
                || (method.DeclaredAccessibility is Accessibility.ProtectedOrInternal && !IsInterfaceProxy);
            if (!isAccessible) {
                WriteDebug?.Invoke($"  [-] Not accessible: {method.DeclaredAccessibility}");
                continue;
            }

            if (!IsInterfaceProxy) {
                if (method.IsAbstract || !(method.IsVirtual || method.IsOverride)) {
                    WriteDebug?.Invoke("  [-] Non-virtual or abstract");
                    continue;
                }
            }

            var unwrappedReturnType = (IdentifierNameSyntax?)null;
            if (returnTypeName.OrdinalStartsWith("System.Threading.Tasks.")) {
                if (Equals(returnTypeName, "System.Threading.Tasks.Task") ||
                    Equals(returnTypeName, "System.Threading.Tasks.ValueTask"))
                    unwrappedReturnType = UnitTypeName;
                else {
                    var bracketIndex = returnTypeName.OrdinalIndexOf('<');
                    var genericName = bracketIndex >= 0 ? returnTypeName[..bracketIndex] : "";
                    if (Equals(genericName, "System.Threading.Tasks.Task") ||
                        Equals(genericName, "System.Threading.Tasks.ValueTask"))
                        unwrappedReturnType = IdentifierName(returnTypeName[(bracketIndex + 1)..^1]);
                }
            }
            if (IsAsyncOnlyProxy && unwrappedReturnType is null) {
                WriteDebug?.Invoke("  [-] Non-async method in async-only proxy");
                continue;
            }

            // Check for [ProxyIgnore]
            var m = method;
            var mustIgnore = false;
            while (m is not null) {
                if (m.GetAttributes().Any(a => Equals(a.AttributeClass?.ToFullName(), ProxyIgnoreAttributeName))) {
                    mustIgnore = true;
                    break;
                }
                m = m.OverriddenMethod;
            }
            if (mustIgnore) {
                WriteDebug?.Invoke("  [-] Has [ProxyIgnore]");
                continue;
            }
            yield return (method, unwrappedReturnType);
        }
    }

    private SyntaxTokenList GetAccessibilityModifiers(IMethodSymbol method)
    {
        if (method.DeclaredAccessibility is Accessibility.Public)
            return TokenList(Token(SyntaxKind.PublicKeyword));

        // C# requires "protected override" when the base method's internals aren't visible to this assembly
        var assembly = SemanticModel.Compilation.Assembly;
        var methodAssembly = method.ContainingAssembly;
        var mustAddInternal = method.DeclaredAccessibility is Accessibility.ProtectedOrInternal
            && (SymbolEqualityComparer.Default.Equals(methodAssembly, assembly)
                || methodAssembly.GivesAccessTo(assembly));
        return mustAddInternal
            ? TokenList(Token(SyntaxKind.ProtectedKeyword), Token(SyntaxKind.InternalKeyword))
            : TokenList(Token(SyntaxKind.ProtectedKeyword));
    }

    private static ExpressionSyntax GetMethodInfoExpression(
        TypeSyntax typeRef,
        IMethodSymbol method,
        ParameterListSyntax parameters)
    {
        var parameterTypes = parameters.Parameters
            .Select(p => TypeOfExpression(p.Type!))
            .ToArray<ExpressionSyntax>();

        return InvocationExpression(
            MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                ProxyHelperTypeName,
                GetMethodInfoMethodName))
            .WithArgumentList(
                ArgumentList(
                    CommaSeparatedList(
                        Argument(
                            TypeOfExpression(typeRef)),
                        Argument(
                            LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(method.Name))),
                        Argument(
                            parameterTypes.Length == 0
                            ? EmptyArrayExpression<Type>()
                            : ImplicitArrayCreationExpression(parameterTypes))
                    )));
    }

    private static FieldDeclarationSyntax CachedInterceptedFieldDef(SyntaxToken name, TypeSyntax returnTypeDef)
    {
        TypeSyntax fieldTypeDef;
        if (!returnTypeDef.IsVoid()) {
            fieldTypeDef = GenericName(Identifier("global::System.Func"))
                .WithTypeArgumentList(TypeArgumentList(CommaSeparatedList(ArgumentListTypeName, returnTypeDef)));
        }
        else {
            fieldTypeDef = GenericName(Identifier("global::System.Action"))
                .WithTypeArgumentList(TypeArgumentList(SingletonSeparatedList<TypeSyntax>(ArgumentListTypeName)));
        }
        return PrivateFieldDef(NullableType(fieldTypeDef), name);
    }

    private SimpleLambdaExpressionSyntax CreateInterceptedLambda(IMethodSymbol method, ParameterListSyntax parameters)
    {
        var returnTypeRef = method.ReturnType.ToTypeRef();
        var isVoidMethod = returnTypeRef.IsVoid();
        var argTypes = parameters.Parameters.Select(p => p.Type!).ToArray();
        var argListGType = GetArgumentListGTypeName(argTypes);
        var argListSType = GetArgumentListSTypeName(argTypes.Length);
        var args = GetLocalName("args", method);
        var ga = GetLocalName("ga", method);
        var sa = GetLocalName("sa", method);

        var statements = new List<StatementSyntax>();
        if (argTypes.Length != 0)
            statements.Add(
                IfHasTypeStatement(args, argListGType, ga.Identifier,
                    AlwaysReturnStatement(isVoidMethod, ProxyOrBaseCall(true, ga))));
        statements.Add(VarStatement(sa.Identifier, CastExpression(argListSType, args)));
        statements.Add(AlwaysReturnStatement(isVoidMethod, ProxyOrBaseCall(false, sa)));
        return SimpleLambdaExpression(Parameter(args.Identifier))
            .WithBlock(Block(List(statements)));

        ExpressionSyntax ProxyOrBaseCall(bool useGenerics, NameSyntax argListVar) {
            var callArgs = new List<ArgumentSyntax>();
            for (var i = 0; i < parameters.Parameters.Count; i++) {
                var expr = (ExpressionSyntax)MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    argListVar,
                    IdentifierName("Item" + i));
                if (!useGenerics || i >= MaxGenericArgumentListItemCount)
                    expr = CastExpression(argTypes[i], expr);
                callArgs.Add(Argument(expr));
            }

            var callTarget = IsInterfaceProxy
                ? (ExpressionSyntax)ParenthesizedExpression(
                    SuppressNullWarning(
                        CastExpression(method.ContainingType.ToTypeRef(), ThisMember(ProxyTargetPropertyName))))
                : BaseExpression();
            var call = InvocationExpression(
                MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    callTarget,
                    IdentifierName(method.Name)),
                ArgumentList(CommaSeparatedList(callArgs))
            );
            return call;
        }
    }

    private static InvocationExpressionSyntax CreateArgumentList(params ArgumentSyntax[] newArgumentListParams)
        => InvocationExpression(
                MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    ArgumentListTypeName,
                    ArgumentListNewMethodName))
            .WithArgumentList(
                ArgumentList(CommaSeparatedList(newArgumentListParams)));

    private void AddProxyInterfaceImplementation()
    {
        Fields.Add(
            PrivateFieldDef(NullableType(InterceptorBindingTypeName), BindingFieldName.Identifier));

        Properties.Add(
            PropertyDeclaration(ProxyMethodTableTypeName, MethodTablePropertyName.Identifier)
                .WithExplicitInterfaceSpecifier(ExplicitInterfaceSpecifier(ProxyInterfaceTypeName))
                .WithExpressionBody(ArrowExpressionClause(MethodTableFieldName))
                .WithSemicolonToken(Token(SyntaxKind.SemicolonToken)));

        var bindingGetterDef = Block(
            IfStatement(
                BinaryExpression(
                    SyntaxKind.EqualsExpression,
                    BindingFieldName,
                    LiteralExpression(SyntaxKind.NullLiteralExpression)),
                ThrowStatement(NoInterceptorMethodName)),
            ReturnStatement(BindingFieldName));
        var bindingSetterDef = Block(
            IfStatement(
                BinaryExpression(
                    SyntaxKind.NotEqualsExpression,
                    BindingFieldName,
                    LiteralExpression(SyntaxKind.NullLiteralExpression)),
                ThrowStatement(InterceptorIsAlreadyBoundMethodName)),
            IfStatement(
                BinaryExpression(
                    SyntaxKind.NotEqualsExpression,
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        ParenthesizedExpression(
                            BinaryExpression(
                                SyntaxKind.CoalesceExpression,
                                ValueParameterName,
                                ThrowExpression<ArgumentNullException>(ValueParameterName.Identifier.Text))),
                        MethodTablePropertyName),
                    MethodTableFieldName),
                ThrowStatement(InvalidInterceptorBindingMethodName)),
            ExpressionStatement(
                AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression,
                    BindingFieldName,
                    ValueParameterName)));

        Properties.Add(
            PropertyDeclaration(InterceptorBindingTypeName, BindingPropertyName.Identifier)
                .WithExplicitInterfaceSpecifier(ExplicitInterfaceSpecifier(ProxyInterfaceTypeName))
                .WithAccessorList(
                    AccessorList(SyntaxList(
                        AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(bindingGetterDef),
                        AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithBody(bindingSetterDef)))));
    }
}
