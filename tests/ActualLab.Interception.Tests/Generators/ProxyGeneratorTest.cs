using System.Reflection;
using ActualLab.Generators;
using ActualLab.Interception;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ActualLab.Tests.Generators;

public class ProxyGeneratorTest
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);
    private static readonly MetadataReference[] MetadataReferences = GetMetadataReferences();

    [Fact]
    public void DisableSymbolTest()
    {
        // arrange
        var options = ParseOptions.WithPreprocessorSymbols(ProxyGenerator.DisableSymbol);
        var compilation = CreateCompilation(CSharpSyntaxTree.ParseText("""
            using System.Threading.Tasks;
            using ActualLab.Interception;

            namespace Demo;

            public interface IDisabledProxy : IRequiresAsyncProxy
            {
                Task Run();
            }
            """, options, "Source0.cs"));

        // act
        var (_, _, result) = Run(compilation);

        // assert
        result.Results.Single().GeneratedSources.Should().BeEmpty();
    }

    [Fact]
    public void SourceHintsMustIncludeGenericArity()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Interception;

            namespace Demo;

            public interface IArityProxy : IRequiresAsyncProxy
            {
                Task Run();
            }

            public interface IArityProxy<T> : IRequiresAsyncProxy
            {
                Task<T> Run();
            }

            public static class First
            {
                public interface INestedProxy : IRequiresAsyncProxy
                {
                    Task Run();
                }
            }

            public static class Second
            {
                public interface INestedProxy : IRequiresAsyncProxy
                {
                    Task Run();
                }
            }
            """);

        // act
        var (_, outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        GetProxySources(result)
            .Select(x => x.HintName)
            .Should().BeEquivalentTo(
                "Demo.IArityProxyProxy.g.cs",
                "Demo.IArityProxy`1Proxy.g.cs",
                "Demo.First+INestedProxyProxy.g.cs",
                "Demo.Second+INestedProxyProxy.g.cs");
    }

    [Fact]
    public void NestedSourceHintMustDifferFromNamespaceHint()
    {
        // arrange
        var nestedCompilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Interception;

            namespace Demo;

            public static class Container
            {
                public interface INestedProxy : IRequiresAsyncProxy
                {
                    Task Run();
                }
            }
            """);
        var namespaceCompilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Interception;

            namespace Demo.Container;

            public interface INestedProxy : IRequiresAsyncProxy
            {
                Task Run();
            }
            """);

        // act
        var (_, nestedOutput, nestedResult) = Run(nestedCompilation);
        var (_, namespaceOutput, namespaceResult) = Run(namespaceCompilation);

        // assert
        AssertNoErrors(nestedOutput, nestedResult);
        AssertNoErrors(namespaceOutput, namespaceResult);
        GetProxySources(nestedResult).Single().HintName
            .Should().Be("Demo.Container+INestedProxyProxy.g.cs");
        GetProxySources(namespaceResult).Single().HintName
            .Should().Be("Demo.Container.INestedProxyProxy.g.cs");
    }

    [Fact]
    public void NestedGenericProxyMustCompile()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Interception;

            namespace Demo;

            public class Container<TOuter>
                where TOuter : class
            {
                public interface INested<TInner> : IRequiresAsyncProxy
                    where TInner : struct
                {
                    Task<TOuter> Run(TInner value);
                }

                public interface INonGeneric : IRequiresAsyncProxy
                {
                    Task<TOuter> Run();
                }
            }
            """);

        // act
        var (_, outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var proxyType = outputCompilation
            .GetSymbolsWithName("INestedProxy", SymbolFilter.Type)
            .OfType<INamedTypeSymbol>()
            .Single();
        proxyType.ContainingType.Should().NotBeNull();
        proxyType.ContainingType!.Name.Should().Be("Container");
        proxyType.AllInterfaces.Should().Contain(x => x.Name == "INested");
        outputCompilation
            .GetSymbolsWithName("INonGenericProxy", SymbolFilter.Type)
            .Should().ContainSingle();
    }

    [Fact]
    public void KeepCodeOfNonGenericProxiesShouldBeCalledFromSingleModuleInitializer()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Interception;
            using ActualLab.Trimming;

            namespace Demo;

            public interface IPlain : IRequiresAsyncProxy
            {
                Task Run();
            }

            public static class Container
            {
                public interface INested : IRequiresAsyncProxy
                {
                    Task Run();
                }
            }

            public interface IGeneric<T> : IRequiresAsyncProxy
            {
                Task<T> Run();
            }

            public static class AppRoots
            {
                public static void Keep()
                {
                    if (CodeKeeper.AlwaysFalse)
                        ActualLabProxies.IGenericProxy<int>.KeepCode();
                }
            }
            """);

        // act
        var (_, outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var rootsCode = GetRootsCode(result);
        rootsCode.Should().Contain("[global::System.Runtime.CompilerServices.ModuleInitializer]");
        rootsCode.Should().Contain("if (!global::ActualLab.Trimming.CodeKeeper.AlwaysFalse)");
        rootsCode.Should().Contain("global::Demo.ActualLabProxies.IPlainProxy.KeepCode();");
        rootsCode.Should().Contain("global::Demo.ActualLabProxies.Container.INestedProxy.KeepCode();");
        rootsCode.Should().NotContain("IGenericProxy");
        GetProxySources(result)
            .Select(x => x.SourceText.ToString())
            .Should().AllSatisfy(x => x.Should().NotContain("ModuleInitializer"));
    }

    [Fact]
    public void PartialProxyUpdatesMustNotRetainGeneratorState()
    {
        // arrange
        var stableTree = Parse("""
            using System.Threading.Tasks;
            using ActualLab.Interception;

            namespace Demo;

            public partial interface IChangingProxy<T> : IRequiresAsyncProxy
                where T : class
            {
                Task<T> A();
            }
            """, "Stable.cs");
        var addedTree = Parse("""
            using System.Threading.Tasks;

            namespace Demo;

            public partial interface IChangingProxy<T>
            {
                Task<T> B();
            }
            """, "Changing.cs");
        var changedTree = Parse("""
            using System.Threading.Tasks;

            namespace Demo;

            public partial interface IChangingProxy<T>
            {
                Task<T> C();
            }
            """, "Changing.cs");
        var generator = new ProxyGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { generator.AsSourceGenerator() },
            parseOptions: ParseOptions);

        // act: generate from the initial tree
        var compilation = CreateCompilation(stableTree);
        (driver, var outputCompilation, var result) = Run(compilation, driver);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain(" A(").And.NotContain(" B(").And.NotContain(" C(");

        // act: add a partial declaration
        compilation = compilation.AddSyntaxTrees(addedTree);
        (driver, outputCompilation, result) = Run(compilation, driver);

        // assert
        AssertNoErrors(outputCompilation, result);
        code = GetGeneratedCode(result);
        code.Should().Contain(" A(").And.Contain(" B(").And.NotContain(" C(");

        // act: replace the added declaration
        compilation = compilation.ReplaceSyntaxTree(addedTree, changedTree);
        (driver, outputCompilation, result) = Run(compilation, driver);

        // assert
        AssertNoErrors(outputCompilation, result);
        code = GetGeneratedCode(result);
        code.Should().Contain(" A(").And.NotContain(" B(").And.Contain(" C(");

        // act: remove the replaced declaration
        compilation = compilation.RemoveSyntaxTrees(changedTree);
        (_, outputCompilation, result) = Run(compilation, driver);

        // assert
        code = GetGeneratedCode(result);
        code.Should().Contain(" A(").And.NotContain(" B(").And.NotContain(" C(");
        AssertNoErrors(outputCompilation, result);

        // assert: the generator keeps no instance state
        typeof(ProxyGenerator)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Should().BeEmpty();
    }

    private static CSharpCompilation CreateCompilation(params string[] sources)
        => CreateCompilation(sources.Select((source, index) => Parse(source, $"Source{index}.cs")).ToArray());

    private static CSharpCompilation CreateCompilation(params SyntaxTree[] syntaxTrees)
        => CSharpCompilation.Create(
            $"ProxyGeneratorTest_{Guid.NewGuid():N}",
            syntaxTrees,
            MetadataReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static SyntaxTree Parse(string source, string path)
        => CSharpSyntaxTree.ParseText(source, ParseOptions, path);

    private static (GeneratorDriver Driver, Compilation Compilation, GeneratorDriverRunResult Result) Run(
        CSharpCompilation compilation,
        GeneratorDriver? driver = null)
    {
        driver ??= CSharpGeneratorDriver.Create(
            new[] { new ProxyGenerator().AsSourceGenerator() },
            parseOptions: ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);
        return (driver, outputCompilation, driver.GetRunResult());
    }

    private static string GetGeneratedCode(GeneratorDriverRunResult result)
        => GetProxySources(result).Single().SourceText.ToString();

    private static IEnumerable<GeneratedSourceResult> GetProxySources(GeneratorDriverRunResult result)
        => result.Results.Single().GeneratedSources.Where(x => x.HintName != ProxyGenerator.RootsHintName);

    private static string GetRootsCode(GeneratorDriverRunResult result)
        => result.Results.Single().GeneratedSources
            .Single(x => x.HintName == ProxyGenerator.RootsHintName)
            .SourceText.ToString();

    private static void AssertNoErrors(Compilation compilation, GeneratorDriverRunResult result)
    {
        result.Diagnostics
            .Where(x => x.Severity == DiagnosticSeverity.Error)
            .Should().BeEmpty();
        compilation.GetDiagnostics()
            .Where(x => x.Severity == DiagnosticSeverity.Error)
            .Should().BeEmpty();
    }

    private static MetadataReference[] GetMetadataReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        paths.Add(typeof(IRequiresAsyncProxy).Assembly.Location);
        paths.Add(typeof(System.Reactive.Unit).Assembly.Location);
        paths.Add(typeof(ActualLab.Trimming.CodeKeeper).Assembly.Location);
        return paths.Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    }
}
