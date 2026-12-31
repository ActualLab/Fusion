using System.Reflection;

namespace ActualLab.Generators.Internal;
using static SyntaxFactory;

/// <summary>
/// Provides Roslyn syntax factory helpers, type name constants, and utility methods
/// for generating proxy class source code.
/// </summary>
public static class GenerationHelpers
{
    public const string SystemReactiveNs = "System.Reactive";
    public const string SystemReactiveGns = $"global::{SystemReactiveNs}";
    public const string SystemRuntimeCompilerServicesNs = "System.Runtime.CompilerServices";
    public const string SystemRuntimeCompilerServicesGns = $"global::{SystemRuntimeCompilerServicesNs}";
    public const string TrimmingNs = "ActualLab.Trimming";
    public const string InterceptionNs = "ActualLab.Interception";
    public const string InterceptionInternalNs = "ActualLab.Interception.Internal";
    public const string InterceptionTrimmingNs = "ActualLab.Interception.Trimming";
    public const string TrimmingGns = $"global::{TrimmingNs}";
    public const string InterceptionGns = $"global::{InterceptionNs}";
    public const string InterceptionInternalGns = $"global::{InterceptionInternalNs}";
    public const string InterceptionTrimmingGns = $"global::{InterceptionTrimmingNs}";
    public const string RequiresFullProxyInterfaceName = $"{InterceptionNs}.IRequiresFullProxy";
    public const string RequireAsyncProxyInterfaceName = $"{InterceptionNs}.IRequiresAsyncProxy";
    public const string ProxyIgnoreAttributeName = $"{InterceptionNs}.ProxyIgnoreAttribute";
    public const string ProxyClassSuffix = "Proxy";
    public const string ProxyNamespaceSuffix = "ActualLabProxies";
    public const int MaxArgumentListItemCount = 10; // Must match MaxItemCount in ArgumentList-Generated.tt
    public const int MaxGenericArgumentListItemCount = 4; // Must match MaxGenericItemCount in ArgumentList-Generated.tt

    // System types
    public static readonly IdentifierNameSyntax UnitTypeName = IdentifierName($"{SystemReactiveGns}.Unit");

    // Types
    public static readonly IdentifierNameSyntax ProxyInterfaceTypeName = IdentifierName($"{InterceptionGns}.IProxy");
    public static readonly IdentifierNameSyntax InterfaceProxyBaseTypeName = IdentifierName($"{InterceptionInternalGns}.InterfaceProxy");
    public static readonly IdentifierNameSyntax ProxyHelperTypeName = IdentifierName($"{InterceptionInternalGns}.ProxyHelper");
    public static readonly IdentifierNameSyntax ArgumentListTypeName = IdentifierName($"{InterceptionGns}.ArgumentList");
    public static readonly IdentifierNameSyntax ArgumentList0TypeName = IdentifierName($"{InterceptionGns}.ArgumentList0");
    public static readonly IdentifierNameSyntax InvocationTypeName = IdentifierName($"{InterceptionGns}.Invocation");
    public static readonly IdentifierNameSyntax CodeKeeperTypeName = IdentifierName($"{TrimmingGns}.CodeKeeper");
    public static readonly IdentifierNameSyntax ProxyCodeKeeperTypeName = IdentifierName($"{InterceptionTrimmingGns}.ProxyCodeKeeper");
    public static readonly IdentifierNameSyntax ArgumentListCodeKeeperTypeName = IdentifierName($"{InterceptionTrimmingGns}.ArgumentListCodeKeeper");
    public static readonly IdentifierNameSyntax ErrorsTypeName = IdentifierName($"{InterceptionInternalGns}.Errors");
    public static readonly IdentifierNameSyntax ProxyMethodTableTypeName = IdentifierName($"{InterceptionGns}.ProxyMethodTable");
    public static readonly IdentifierNameSyntax InterceptorBindingTypeName = IdentifierName($"{InterceptionGns}.InterceptorBinding");
    public static readonly TypeSyntax MethodInfoType = typeof(MethodInfo).ToTypeRef();
    public static readonly TypeSyntax NullableMethodInfoType = NullableType(MethodInfoType);
    public static readonly TypeSyntax HandlerFuncTypeName = GenericName(Identifier("global::System.Func"))
        .WithTypeArgumentList(TypeArgumentList(CommaSeparatedList<TypeSyntax>(
            IdentifierName($"{InterceptionGns}.Invocation"),
            NullableType(PredefinedType(Token(SyntaxKind.ObjectKeyword))))));
    // Methods
    public static readonly IdentifierNameSyntax ArgumentListNewMethodName = IdentifierName("New");
    public static readonly IdentifierNameSyntax GetMethodInfoMethodName = IdentifierName("GetMethodInfo");
    public static readonly IdentifierNameSyntax GetAndCacheHandlerMethodName = IdentifierName("GetAndCacheHandler");
    public static readonly IdentifierNameSyntax InvokeMethodName = IdentifierName("Invoke");
    public static readonly ExpressionSyntax ReferenceEqualsMethodName = ParseExpression("object.ReferenceEquals");
    public static readonly IdentifierNameSyntax NoHandlerFieldName = IdentifierName("NoHandler");
    public static readonly IdentifierNameSyntax InvocationArgumentsPropertyName = IdentifierName("Arguments");
    public static readonly IdentifierNameSyntax NoInterceptorMethodName = IdentifierName("NoInterceptor");
    public static readonly IdentifierNameSyntax InterceptorIsAlreadyBoundMethodName = IdentifierName("InterceptorIsAlreadyBound");
    public static readonly IdentifierNameSyntax InvalidInterceptorBindingMethodName = IdentifierName("InvalidInterceptorBinding");
    public static readonly IdentifierNameSyntax KeepCodeMethodName = IdentifierName("KeepCode");
    public static readonly IdentifierNameSyntax AlwaysFalseFieldName = IdentifierName("AlwaysFalse");
    public static readonly GenericNameSyntax CodeKeeperKeepMethodName = GenericName("Keep");
    public static readonly GenericNameSyntax CodeKeeperKeepProxyGenericMethodName = GenericName("KeepProxy");
    public static readonly GenericNameSyntax CodeKeeperKeepAsyncMethodGenericMethodName = GenericName("KeepAsyncMethod");
    public static readonly GenericNameSyntax CodeKeeperKeepSyncMethodGenericMethodName = GenericName("KeepSyncMethod");
    public static readonly GenericNameSyntax CodeKeeperKeepStaticFuncInvokerGenericMethodName = GenericName("KeepStaticFuncInvoker");
    public static readonly GenericNameSyntax CodeKeeperKeepStaticActionInvokerGenericMethodName = GenericName("KeepStaticActionInvoker");
    // Properties, fields, locals
    public static readonly IdentifierNameSyntax ProxyTargetPropertyName = IdentifierName("ProxyTarget");
    public static readonly IdentifierNameSyntax BindingPropertyName = IdentifierName("Binding");
    public static readonly IdentifierNameSyntax MethodTablePropertyName = IdentifierName("MethodTable");
    public static readonly IdentifierNameSyntax MethodTableFieldName = IdentifierName("__methodTable");
    public static readonly IdentifierNameSyntax BindingFieldName = IdentifierName("__binding");
    public static readonly IdentifierNameSyntax ValueParameterName = IdentifierName("value");

    // Helpers

    // Local variables share the scope with the proxied method's parameters, so their names must differ
    public static IdentifierNameSyntax GetLocalName(string name, IMethodSymbol method)
    {
        while (method.Parameters.Any(p => string.Equals(p.Name, name, StringComparison.Ordinal)))
            name += "_";
        return IdentifierName(name);
    }

    // Unlike a simple name, this one can't be shadowed by the proxied method's parameter
    public static MemberAccessExpressionSyntax ThisMember(IdentifierNameSyntax name)
        => MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, ThisExpression(), name);

    public static NameSyntax GetArgumentListSTypeName(int itemCount)
        => itemCount == 0
            ? ArgumentList0TypeName
            : IdentifierName($"{InterceptionGns}.ArgumentListS{itemCount}");

    public static NameSyntax GetArgumentListGTypeName(params TypeSyntax[] itemTypes)
    {
        if (itemTypes.Length == 0)
            return ArgumentList0TypeName;

        var genericArgTypes = itemTypes.Take(MaxGenericArgumentListItemCount);
        return GenericName($"{InterceptionGns}.ArgumentListG{itemTypes.Length}")
            .WithTypeArgumentList(TypeArgumentList(CommaSeparatedList(genericArgTypes)));
    }

    public static bool HaveCompatibleCallableSignatures(IMethodSymbol x, IMethodSymbol y)
    {
        if (!string.Equals(x.Name, y.Name, StringComparison.Ordinal)
            || x.Arity != y.Arity
            || x.Parameters.Length != y.Parameters.Length
            || x.ReturnsByRef != y.ReturnsByRef
            || x.ReturnsByRefReadonly != y.ReturnsByRefReadonly
            || !HaveCompatibleSignatureTypes(x.ReturnType, y.ReturnType))
            return false;

        for (var i = 0; i < x.Parameters.Length; i++) {
            var xp = x.Parameters[i];
            var yp = y.Parameters[i];
            if (xp.RefKind != yp.RefKind
                || !HaveCompatibleSignatureTypes(xp.Type, yp.Type))
                return false;
        }
        return true;
    }

    public static ObjectCreationExpressionSyntax NewExpression(TypeSyntax type, params ExpressionSyntax[] arguments)
        => ObjectCreationExpression(type)
            .WithArgumentList(ArgumentList(CommaSeparatedList(arguments.Select(Argument))));

    public static InvocationExpressionSyntax EmptyArrayExpression<TItem>()
        => EmptyArrayExpression(typeof(TItem).ToTypeRef());
    public static InvocationExpressionSyntax EmptyArrayExpression(TypeSyntax itemTypeRef)
        => InvocationExpression(
            MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression,
                MemberAccessExpression(
                    SyntaxKind.SimpleMemberAccessExpression,
                    AliasQualifiedName(
                        IdentifierName(Token(SyntaxKind.GlobalKeyword)),
                        IdentifierName("System")),
                    IdentifierName("Array")),
                GenericName(Identifier("Empty"))
                    .WithTypeArgumentList(
                        TypeArgumentList(
                            SingletonSeparatedList(
                                itemTypeRef
                            )))));

    public static ImplicitArrayCreationExpressionSyntax ImplicitArrayCreationExpression(params ExpressionSyntax[] itemExpressions)
        => SyntaxFactory.ImplicitArrayCreationExpression(
            InitializerExpression(
                SyntaxKind.ArrayInitializerExpression,
                CommaSeparatedList(itemExpressions)));

    public static FieldDeclarationSyntax PrivateFieldDef(TypeSyntax type, SyntaxToken name, ExpressionSyntax? initializer = null)
        => PrivateFieldDef(type, name, false, initializer);
    public static FieldDeclarationSyntax PrivateStaticFieldDef(TypeSyntax type, SyntaxToken name, ExpressionSyntax? initializer = null)
        => PrivateFieldDef(type, name, true, initializer);
    public static FieldDeclarationSyntax PrivateStaticReadonlyFieldDef(TypeSyntax type, SyntaxToken name, ExpressionSyntax initializer)
        => PrivateFieldDef(type, name, true, initializer)
            .AddModifiers(Token(SyntaxKind.ReadOnlyKeyword));
    public static FieldDeclarationSyntax PrivateFieldDef(TypeSyntax type, SyntaxToken name, bool isStatic, ExpressionSyntax? initializer = null)
    {
        var initializerClause = initializer is null
            ? null
            : EqualsValueClause(initializer);
        var fieldDeclaration = FieldDeclaration(
            VariableDeclaration(type)
                .WithVariables(SingletonSeparatedList(
                    VariableDeclarator(name, null, initializerClause))));
        return fieldDeclaration.WithModifiers(isStatic
            ? TokenList(Token(SyntaxKind.PrivateKeyword), Token(SyntaxKind.StaticKeyword))
            : TokenList(Token(SyntaxKind.PrivateKeyword)));
    }

    public static LocalDeclarationStatementSyntax VarStatement(SyntaxToken name, ExpressionSyntax initializer)
        => LocalDeclarationStatement(
            VariableDeclaration(VarIdentifierDef())
                .WithVariables(SingletonSeparatedList(
                    VariableDeclarator(name)
                        .WithInitializer(EqualsValueClause(initializer)))));

    public static StatementSyntax IfHasTypeStatement(
        ExpressionSyntax expression,
        TypeSyntax typeSyntax,
        SyntaxToken varIdentifier,
        StatementSyntax trueStatement,
        StatementSyntax? falseStatement = null)
        => IfStatement(
            IsPatternExpression(
                expression,
                DeclarationPattern(
                    typeSyntax,
                    SingleVariableDesignation(varIdentifier))),
            trueStatement,
            falseStatement is not null ? ElseClause(falseStatement) : null);

    public static StatementSyntax AlwaysReturnStatement(bool returnsVoid, ExpressionSyntax expression)
        => !returnsVoid
            ? ReturnStatement(expression)
            : Block(ExpressionStatement(expression), ReturnStatement());

    public static StatementSyntax MaybeReturnStatement(bool mustReturn, ExpressionSyntax expression)
        => mustReturn
            ? ReturnStatement(expression)
            : ExpressionStatement(expression);

    public static ThrowStatementSyntax ThrowStatement(IdentifierNameSyntax methodName)
        => SyntaxFactory.ThrowStatement(
            InvocationExpression(
                    MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        ErrorsTypeName,
                        methodName))
                .WithArgumentList(ArgumentList()));

    public static ThrowExpressionSyntax ThrowExpression<TException>(string message)
        where TException : Exception
        => SyntaxFactory.ThrowExpression(
            ObjectCreationExpression(typeof(TException).ToTypeRef())
                .WithArgumentList(
                    ArgumentList(
                        SingletonSeparatedList(
                            Argument(
                                LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(message)))))));

    public static PostfixUnaryExpressionSyntax SuppressNullWarning(ExpressionSyntax expression)
        => PostfixUnaryExpression(SyntaxKind.SuppressNullableWarningExpression, expression);

    public static AssignmentExpressionSyntax CoalesceAssignmentExpression(ExpressionSyntax left, ExpressionSyntax right)
        => AssignmentExpression(SyntaxKind.CoalesceAssignmentExpression, left, right);

    public static SeparatedSyntaxList<TNode> CommaSeparatedList<TNode>(params TNode[] nodes)
        where TNode : SyntaxNode
        => CommaSeparatedList((IEnumerable<TNode>)nodes);

    public static SeparatedSyntaxList<TNode> CommaSeparatedList<TNode>(IEnumerable<TNode> nodes)
        where TNode : SyntaxNode
    {
        var list = new List<SyntaxNodeOrToken>();
        foreach (var nodeOrToken in nodes) {
            if (list.Count > 0)
                list.Add(Token(SyntaxKind.CommaToken));
            list.Add(nodeOrToken);
        }
        return SeparatedList<TNode>(NodeOrTokenList(list));
    }

    public static SyntaxList<TNode> SyntaxList<TNode>(params TNode[] nodes)
        where TNode : SyntaxNode
        => new(nodes);

    public static IdentifierNameSyntax VarIdentifierDef()
        => IdentifierName(
            Identifier(
                TriviaList(),
                SyntaxKind.VarKeyword,
                "var",
                "var",
                TriviaList()));

    // Private methods

    private static bool HaveCompatibleSignatureTypes(ITypeSymbol x, ITypeSymbol y)
    {
        if (SymbolEqualityComparer.Default.Equals(x, y))
            return true;
        if (x is ITypeParameterSymbol xtp && y is ITypeParameterSymbol ytp)
            return xtp.TypeParameterKind == TypeParameterKind.Method
                && ytp.TypeParameterKind == TypeParameterKind.Method
                && xtp.Ordinal == ytp.Ordinal;
        if (x is IArrayTypeSymbol xa && y is IArrayTypeSymbol ya)
            return xa.Rank == ya.Rank
                && HaveCompatibleSignatureTypes(xa.ElementType, ya.ElementType);
        if (x is IPointerTypeSymbol xp && y is IPointerTypeSymbol yp)
            return HaveCompatibleSignatureTypes(xp.PointedAtType, yp.PointedAtType);
        if (x is IFunctionPointerTypeSymbol xf && y is IFunctionPointerTypeSymbol yf)
            return HaveCompatibleCallableSignatures(xf.Signature, yf.Signature);
        if (x is not INamedTypeSymbol xn || y is not INamedTypeSymbol yn
            || !SymbolEqualityComparer.Default.Equals(xn.OriginalDefinition, yn.OriginalDefinition)
            || xn.TypeArguments.Length != yn.TypeArguments.Length)
            return false;

        for (var i = 0; i < xn.TypeArguments.Length; i++) {
            if (!HaveCompatibleSignatureTypes(xn.TypeArguments[i], yn.TypeArguments[i]))
                return false;
        }
        return true;
    }
}
