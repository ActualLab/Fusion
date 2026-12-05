using ActualLab.Generators;
using MessagePack;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ActualLab.Tests.Generators;

public class SerializationRootsGeneratorTest
{
    // The generated factory's NET9_0_OR_GREATER branch creates the formatters, so it must compile here too
    private static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(LanguageVersion.Preview)
        .WithPreprocessorSymbols(
            SerializationRootsGenerator.EnableSymbol, "NET8_0_OR_GREATER", "NET9_0_OR_GREATER");
    private const string Constraints
        = "where TWriteBuffer : struct, SerializerFoundation.IWriteBuffer "
        + "where TReadBuffer : struct, SerializerFoundation.IReadBuffer";
    private static readonly MetadataReference[] MetadataReferences = GetMetadataReferences();

    [Fact]
    public void MessagePackRootsTest()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System;
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using ActualLab;
            using ActualLab.Time;
            using MessagePack;

            namespace Demo;

            public interface IService
            {
                Task<Option<int>> GetOption(List<Moment> moments, Moment? moment);
                Task<Moment[]> GetArray(Dictionary<string, Moment> map);
                Task<Page<long>> GetPage();
                Task<Page<string>> GetStringPage();
                Task<byte[]> GetBytes(int? count);
            }

            [MessagePackObject]
            public class Page<T>
            {
                [Key(0)] public Option<T> After { get; set; }
            }

            [MessagePackSerializable(typeof(Page<string>))]
            public partial class SerializationRoots { }

            public class Impl
            {
                private List<TimeSpan> _state = new();
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain("factory.RegisterHarvested<global::ActualLab.Option<global::System.Int32>>(Instance);");
        code.Should().Contain(
            "new global::ActualLab.Serialization.Internal.OptionMessagePackFormatter<"
            + "TWriteBuffer, TReadBuffer, int>();");
        code.Should().Contain(
            "new global::MessagePack.Formatters.ListFormatter<TWriteBuffer, TReadBuffer, "
            + "global::ActualLab.Time.Moment>();");
        code.Should().Contain("NullableFormatter<TWriteBuffer, TReadBuffer, global::ActualLab.Time.Moment>();");
        code.Should().Contain("ArrayFormatter<TWriteBuffer, TReadBuffer, global::ActualLab.Time.Moment>();");
        code.Should().Contain(
            "DictionaryFormatter<TWriteBuffer, TReadBuffer, string, global::ActualLab.Time.Moment>(null);");
        // A data member of a closed serializable type
        code.Should().Contain("OptionMessagePackFormatter<TWriteBuffer, TReadBuffer, long>();");
        // Private state of a non-serializable type isn't serialized
        code.Should().NotContain("System.TimeSpan");
        // MessagePack's built-in formatters serve these, and byte[] isn't an array on the wire
        code.Should().NotContain("global::System.Byte[]").And.NotContain("global::System.Nullable<global::System.Int32>");
        // The formatter of a generic [MessagePackObject] type is internal to MessagePack's generated code,
        // so only its declaration with [MessagePackSerializable] makes MessagePack serve it under NativeAOT
        result.Diagnostics.Where(d => d.Id == "ALG0005").Select(d => d.GetMessage())
            .Should().ContainSingle().Which.Should().Contain("Demo.Page<long>");
    }

    [Fact]
    public void CalledMethodTypeArgumentsShouldBeRooted()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System;
            using ActualLab;
            using ActualLab.Serialization;
            using ActualLab.Time;

            namespace Demo;

            public enum Mode { A, B }

            public static class Store
            {
                public static T Get<T>(string key) => default!;
                public static void Set<T>(string key, T value) { }
                public static Func<string, T> Getter<T>() => Get<T>;
            }

            public class Impl
            {
                private Box<Mode> _mode = Store.Get<Box<Mode>>("mode");

                private void Run<T>()
                {
                    Store.Set("flag", Box.New(true));
                    Store.Set("moments", new Moment[0]);
                    var getter = Store.Getter<Option<Moment>>();
                    Store.Get<T>("open");
                    _ = (Func<string, Option<TimeSpan>>)Store.Get<Option<TimeSpan>>;
                }
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain("BoxMessagePackFormatter<TWriteBuffer, TReadBuffer, global::Demo.Mode>();");
        // Inferred type arguments
        code.Should().Contain("BoxMessagePackFormatter<TWriteBuffer, TReadBuffer, bool>();");
        code.Should().Contain("ArrayFormatter<TWriteBuffer, TReadBuffer, global::ActualLab.Time.Moment>();");
        code.Should().Contain(
            "OptionMessagePackFormatter<TWriteBuffer, TReadBuffer, global::ActualLab.Time.Moment>();");
        // A method group
        code.Should().Contain("OptionMessagePackFormatter<TWriteBuffer, TReadBuffer, global::System.TimeSpan>();");
    }

    [Fact]
    public void DeclaredGenericFormattersShouldBeCreatedAndPrecompiled()
    {
        // arrange
        var compilation = CreateCompilation($$"""
            using System.Threading.Tasks;
            using ActualLab;
            using ActualLab.Serialization;
            using ActualLab.Time;
            using MessagePack;

            [assembly: MessagePackGenericFormatter(typeof(Demo.Change<>), typeof(Demo.ChangeFormatter<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Change<>), typeof(Demo.ChangeFormatter<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Keyword<>), typeof(Demo.@class.@event<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Pair<,>), typeof(Demo.Formatters.PairFormatter<,,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Global<>), typeof(GlobalFormatter<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Bad<>), typeof(Demo.BadFormatter<,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Closed<int>), typeof(Demo.ClosedFormatter<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.NotFormatted<>), typeof(Demo.NotAFormatter<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Conflict<>), typeof(Demo.ConflictFormatter1<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Demo.Conflict<>), typeof(Demo.ConflictFormatter2<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Option<>), typeof(Demo.ForeignFormatter<,,>))]

            public class GlobalFormatter<TWriteBuffer, TReadBuffer, T>
                : Demo.FormatterBase<TWriteBuffer, TReadBuffer, Demo.Global<T>> {{Constraints}} { }

            namespace Demo
            {
                public interface IService
                {
                    Task<Change<int>> Get(Change<Moment> change, Pair<string, long> pair, Global<int> global);
                    Task<Keyword<int>> GetKeyword();
                    Task<Bad<int>> GetBad(Closed<int> closed, NotFormatted<int> notFormatted, Conflict<int> conflict);
                    Task<Option<long>> GetOption();
                }

                [MessagePackObject]
                public class Change<T>
                {
                    [Key(0)] public T Value { get; set; } = default!;
                }

                public class Pair<T1, T2> { }
                public class Keyword<T> { }
                public class Global<T> { }
                public class Bad<T> { }
                public class Closed<T> { }
                public class NotFormatted<T> { }
                public class Conflict<T> { }

                public abstract class FormatterBase<TWriteBuffer, TReadBuffer, TValue>
                    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, TValue> {{Constraints}}
                {
                    public void Initialize(MessagePackFormatterResolver resolver) { }
                    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, TValue value) { }
                    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref TValue value) { }
                }

                public class ChangeFormatter<TWriteBuffer, TReadBuffer, T>
                    : FormatterBase<TWriteBuffer, TReadBuffer, Change<T>> {{Constraints}} { }
                public static class Formatters
                {
                    public class PairFormatter<TWriteBuffer, TReadBuffer, T1, T2>
                        : FormatterBase<TWriteBuffer, TReadBuffer, Pair<T1, T2>> {{Constraints}} { }
                }
                public static class @class
                {
                    public class @event<TWriteBuffer, TReadBuffer, T>
                        : FormatterBase<TWriteBuffer, TReadBuffer, Keyword<T>> {{Constraints}} { }
                }
                public class BadFormatter<TWriteBuffer, TReadBuffer> { }
                public class ClosedFormatter<TWriteBuffer, TReadBuffer, T>
                    : FormatterBase<TWriteBuffer, TReadBuffer, Closed<T>> {{Constraints}} { }
                public class NotAFormatter<TWriteBuffer, TReadBuffer, T> { }
                public class ConflictFormatter1<TWriteBuffer, TReadBuffer, T>
                    : FormatterBase<TWriteBuffer, TReadBuffer, Conflict<T>> {{Constraints}} { }
                public class ConflictFormatter2<TWriteBuffer, TReadBuffer, T>
                    : FormatterBase<TWriteBuffer, TReadBuffer, Conflict<T>> {{Constraints}} { }
                public class ForeignFormatter<TWriteBuffer, TReadBuffer, T>
                    : FormatterBase<TWriteBuffer, TReadBuffer, Option<T>> {{Constraints}} { }
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        // Unlike MessagePack's own formatters, a declared one serves primitive type arguments too
        code.Should().Contain("new global::Demo.ChangeFormatter<TWriteBuffer, TReadBuffer, int>();");
        code.Should().Contain(
            "new global::Demo.ChangeFormatter<TWriteBuffer, TReadBuffer, global::ActualLab.Time.Moment>();");
        code.Should().Contain("new global::Demo.Formatters.PairFormatter<TWriteBuffer, TReadBuffer, string, long>();");
        code.Should().Contain("new global::GlobalFormatter<TWriteBuffer, TReadBuffer, int>();");
        code.Should().Contain("new global::Demo.@class.@event<TWriteBuffer, TReadBuffer, int>();");
        code.Should().Contain("global::ActualLab.Serialization.PrecompiledMessagePackFormatterFactory"
            + ".Register<global::Demo.Change<global::System.Int32>>(Instance);");
        // ActualLab's own types and MessagePack's collections are only harvested: an explicit closed
        // registration of them must keep its precedence
        code.Should().Contain(
            "factory.RegisterHarvested<global::ActualLab.Option<global::System.Int64>>(Instance);");
        code.Should().NotContain("PrecompiledMessagePackFormatterFactory.Register<global::ActualLab.Option");
        code.Should().NotContain("ForeignFormatter");
        foreach (var name in new[] { "BadFormatter", "ClosedFormatter", "NotAFormatter", "ConflictFormatter" })
            code.Should().NotContain(name);
        result.Diagnostics.Should().NotContain(d => d.Id == "ALG0005");
        var errors = result.Diagnostics.Where(d => d.Id == "ALG0006").Select(d => d.GetMessage()).ToList();
        errors.Should().HaveCount(5);
        errors.Should().ContainSingle(m => m.Contains("Demo.Bad<>") && m.Contains("TWriteBuffer, TReadBuffer"));
        errors.Should().ContainSingle(m => m.Contains("Demo.Closed<int>") && m.Contains("generic type definitions"));
        errors.Should().ContainSingle(m => m.Contains("Demo.NotFormatted<>") && m.Contains("must implement"));
        errors.Should().ContainSingle(m => m.Contains("Demo.Conflict<T>") && m.Contains("different formatter"));
        errors.Should().ContainSingle(m => m.Contains("ActualLab.Option<>") && m.Contains("assembly declaring"));
        result.Diagnostics.Where(d => d.Id == "ALG0006")
            .Should().OnlyContain(d => d.Location.IsInSource, "they point at the attribute");
    }

    [Fact]
    public void GenericFormattersDeclaredInReferencedAssemblyShouldBeCreated()
    {
        // arrange
        var library = CreateCompilation($$"""
            using ActualLab.Serialization;
            using MessagePack;

            [assembly: MessagePackGenericFormatter(typeof(Lib.Maybe<>), typeof(Lib.MaybeFormatter<,,>))]
            [assembly: MessagePackGenericFormatter(typeof(Lib.Hidden<>), typeof(Lib.HiddenFormatter<,,>))]

            namespace Lib;

            public class Maybe<T> { }
            public class Hidden<T> { }

            public class MaybeFormatter<TWriteBuffer, TReadBuffer, T>
                : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Maybe<T>> {{Constraints}}
            {
                public void Initialize(MessagePackFormatterResolver resolver) { }
                public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Maybe<T> value) { }
                public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Maybe<T> value) { }
            }

            internal class HiddenFormatter<TWriteBuffer, TReadBuffer, T>
                : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Hidden<T>> {{Constraints}}
            {
                public void Initialize(MessagePackFormatterResolver resolver) { }
                public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Hidden<T> value) { }
                public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Hidden<T> value) { }
            }
            """);
        using var stream = new MemoryStream();
        library.Emit(stream).Success.Should().BeTrue();
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using Lib;

            namespace Demo;

            public interface IService
            {
                Task<Maybe<string>> Get(Hidden<int> hidden);
            }
            """).AddReferences(MetadataReference.CreateFromImage(stream.ToArray()));

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain("new global::Lib.MaybeFormatter<TWriteBuffer, TReadBuffer, string>();");
        code.Should().NotContain("HiddenFormatter");
        // Only the assembly declaring an invalid mapping reports it
        result.Diagnostics.Should().NotContain(d => d.Id == "ALG0006");
    }

    [Fact]
    public void EnumsShouldGetTheirFormatters()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using MessagePack;

            namespace Demo;

            public interface IService
            {
                Task<Presence> Get(Kind kind, Presence? fallback);
                Task<Custom> GetCustom();
            }

            public enum Presence { Offline, Online }
            public enum Kind : byte { A, B }
            [MessagePackFormatter(typeof(CustomFormatter))]
            public enum Custom { X }
            public class CustomFormatter { }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        // The formatters MessagePack's EnumFormatterFactory<T> picks, so the bytes are the same
        code.Should().Contain("new global::MessagePack.Formatters.EnumInt32Formatter<"
            + "TWriteBuffer, TReadBuffer, global::Demo.Presence>();");
        code.Should().Contain(
            "new global::MessagePack.Formatters.EnumByteFormatter<TWriteBuffer, TReadBuffer, global::Demo.Kind>();");
        code.Should().Contain("factory.RegisterHarvested<global::Demo.Presence>(Instance);");
        code.Should().Contain("NullableFormatter<TWriteBuffer, TReadBuffer, global::Demo.Presence>();");
        code.Should().NotContain("PrecompiledMessagePackFormatterFactory.Register<global::Demo.Presence>");
        // MessagePack's source generator compiles a type-level [MessagePackFormatter]
        code.Should().NotContain("global::Demo.Custom>");
    }

    [Fact]
    public void RpcStreamShouldBeServedByItsFormatter()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Rpc;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<RpcStream<int>> GetStream(RpcStream<byte[]> input);
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain(
            "new global::ActualLab.Rpc.Serialization.Internal.RpcStreamMessagePackFormatter<"
            + "TWriteBuffer, TReadBuffer, int>();");
        code.Should().Contain(
            "factory.RegisterHarvested<global::ActualLab.Rpc.RpcStream<global::System.Byte[]>>(Instance);");
        code.Should().Contain("global::ActualLab.Serialization.PrecompiledMessagePackFormatterFactory"
            + ".Register<global::ActualLab.Rpc.RpcStream<global::System.Byte[]>>(Instance);");
        result.Diagnostics.Should().NotContain(d => d.Id == "ALG0005" || d.Id == "ALG0006");
    }

    [Fact]
    public void RpcStreamItemArrayShouldBeRooted()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Threading.Tasks;
            using ActualLab.Rpc;
            using ActualLab.Time;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<RpcStream<Moment>> GetStream();
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain("ArrayFormatter<TWriteBuffer, TReadBuffer, global::ActualLab.Time.Moment>();",
            "RpcStream<T> sends its batches as T[]");
    }

    [Fact]
    public void SystemJsonTest()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Api;
            using ActualLab.Rpc;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<Dto> Get(Other other, ApiArray<int> items, string text);
            }

            public class Dto
            {
                public Inner Inner { get; set; } = new();
            }

            public class Inner;

            public class Other;

            [JsonSerializable(typeof(Dto))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        // System.Text.Json's own generator doesn't run here, so the context doesn't compile
        var (_, result) = Run(compilation);

        // assert
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        var code = GetGeneratedCode(result);
        code.Should().Contain("ApiArrayJsonConverter.Converter<global::System.Int32>>();");
        code.Should().Contain("JsonSerializableTypesAttribute(typeof(global::Demo.Dto))]");
        // Dto and Inner are covered by the context, string by ActualLab.Core's one
        var uncoveredTypes = result.Diagnostics
            .Where(d => d.Id == "ALG0004")
            .Select(d => d.GetMessage().Split('\'')[1])
            .ToList();
        uncoveredTypes.Should().BeEquivalentTo("Demo.Other", "ActualLab.Api.ApiArray<int>");
    }

    [Fact]
    public void ContextUnrelatedToRpcShouldNotTriggerALG0004()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Rpc;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<Dto> Get(Other other, string text);
            }

            public class Dto;

            public class Other;

            public class Settings
            {
                public string Name { get; set; } = "";
            }

            [JsonSerializable(typeof(Settings))]
            [JsonSerializable(typeof(string))]
            internal partial class SettingsJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        result.Diagnostics.Where(d => d.Id == "ALG0004").Should().BeEmpty();
    }

    [Fact]
    public void ConverterTypeArgumentsShouldBeCovered()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Api;
            using ActualLab.Compliance;
            using ActualLab.Rpc;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<ApiArray<Foo>> Get();
                Task<SanitizedString<Sanitizers.Hidden>> GetSecret();
            }

            public class Foo;

            [JsonSerializable(typeof(ApiArray<Foo>))]
            [JsonSerializable(typeof(SanitizedString<Sanitizers.Hidden>))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        // ApiArray<Foo>'s converter serializes Foo, which the context doesn't include;
        // SanitizedString's type argument is a constrained policy type, not data
        GetUncoveredTypes(result).Should().BeEquivalentTo("Demo.Foo");
    }

    [Fact]
    public void ConverterTypeArgumentsInsideDtosShouldBeCovered()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Collections.Generic;
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Api;
            using ActualLab.Rpc;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<Dto> Get();
                Task<List<ApiArray<Bar>>> List();
            }

            public class Dto
            {
                public ApiArray<Foo> Items { get; set; }
            }

            public class Foo;

            public class Bar;

            [JsonSerializable(typeof(Dto))]
            [JsonSerializable(typeof(List<ApiArray<Bar>>))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        // ApiArray's converter serializes Foo and Bar, which the context doesn't include
        GetUncoveredTypes(result).Should().BeEquivalentTo("Demo.Foo", "Demo.Bar");
    }

    [Fact]
    public void ConverterWithUnsatisfiedConstraintShouldNotBeRooted()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;

            namespace Demo;

            public interface IService
            {
                Task<Box<int>> Get();
            }

            public class Base
            {
                // An implicit conversion doesn't satisfy a type constraint
                public static implicit operator Base(int value) => new();
            }

            [JsonConverter(typeof(BoxConverterFactory))]
            public readonly struct Box<T>
            {
                public T Value { get; init; }
            }

            public class BoxConverterFactory : JsonConverterFactory
            {
                public override bool CanConvert(Type typeToConvert) => true;

                public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
                    => null!;

                public class Converter<T> : JsonConverter<Box<T>> where T : Base
                {
                    public override Box<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
                        => default;

                    public override void Write(Utf8JsonWriter writer, Box<T> value, JsonSerializerOptions options)
                    { }
                }
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var generatedSources = result.Results.Single().GeneratedSources;
        string.Concat(generatedSources.Select(s => s.SourceText.ToString()))
            .Should().NotContain("BoxConverterFactory.Converter<");
    }

    [Fact]
    public void ContextServingRpcThroughConverterShouldTriggerALG0004()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Api;
            using ActualLab.Rpc;

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<ApiArray<Dto>> Get(Other other);
            }

            public class Dto;

            public class Other;

            [JsonSerializable(typeof(Dto))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        GetUncoveredTypes(result).Should().BeEquivalentTo("ActualLab.Api.ApiArray<Demo.Dto>", "Demo.Other");
    }

    [Fact]
    public void NullIgnoreJsonCoverageShouldNotBreakGenerator()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Rpc;
            using ActualLab.Serialization;

            [assembly: IgnoreJsonCoverage(null!)]

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<Dto> Get(Other other);
            }

            public class Dto;

            public class Other;

            [JsonSerializable(typeof(Dto))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        GetUncoveredTypes(result).Should().BeEquivalentTo("Demo.Other");
    }

    [Fact]
    public void ObsoleteTypesShouldBeRooted()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System;
            using System.Collections.Generic;
            using System.Threading.Tasks;

            namespace Demo;

            public interface IService
            {
                Task<List<LegacyDto>> Get();
                [Obsolete("Use Get", true)]
                Task<List<RemovedDto>> GetRemoved();
            }

            [Obsolete]
            public class LegacyDto { }

            [Obsolete("Removed", true)]
            public class RemovedDto { }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        var code = GetGeneratedCode(result);
        code.Should().Contain("ListFormatter<TWriteBuffer, TReadBuffer, global::Demo.LegacyDto>();");
        // An [Obsolete(error: true)] type can't be named, so the generated code can't create its formatter
        code.Should().NotContain("ListFormatter<TWriteBuffer, TReadBuffer, global::Demo.RemovedDto>");
    }

    [Fact]
    public void ConverterWithSatisfiedConstraintShouldBeRooted()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;

            namespace Demo;

            public interface IService
            {
                Task<Box<int>> Get();
            }

            [JsonConverter(typeof(BoxConverterFactory))]
            public readonly struct Box<T> where T : IComparable
            {
                public T Value { get; init; }
            }

            public class BoxConverterFactory : JsonConverterFactory
            {
                public override bool CanConvert(Type typeToConvert) => true;

                public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
                    => null!;

                public class Converter<T> : JsonConverter<Box<T>> where T : IComparable
                {
                    public override Box<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
                        => default;

                    public override void Write(Utf8JsonWriter writer, Box<T> value, JsonSerializerOptions options)
                    { }
                }
            }
            """);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        AssertNoErrors(outputCompilation, result);
        GetGeneratedCode(result).Should().Contain("BoxConverterFactory.Converter<global::System.Int32>>();");
    }

    [Fact]
    public void IgnoreJsonCoverageShouldSuppressALG0004()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using ActualLab.Api;
            using ActualLab.Rpc;
            using ActualLab.Serialization;

            [assembly: IgnoreJsonCoverage(typeof(Demo.Other))]
            [assembly: IgnoreJsonCoverage(typeof(ApiArray<>))]

            namespace Demo;

            public interface IService : IRpcService
            {
                Task<Dto> Get(Other other, ApiArray<int> items, ApiOption<int> option);
            }

            public class Dto;

            public class Other;

            [JsonSerializable(typeof(Dto))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        var uncoveredTypes = result.Diagnostics
            .Where(d => d.Id == "ALG0004")
            .Select(d => d.GetMessage().Split('\'')[1])
            .ToList();
        uncoveredTypes.Should().BeEquivalentTo("ActualLab.Api.ApiOption<int>");
    }

    [Fact]
    public void UnusualTypesShouldNotBreakGeneratedCode()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System;
            using System.Collections.Generic;
            using System.Runtime.Serialization;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Threading.Tasks;
            using MessagePack;

            namespace Demo;

            public interface IService
            {
                Task<List<dynamic>> GetDynamic();
                Task<List<Old>> GetObsolete();
                Task<List<GeneratedElsewhere>> GetGenerated(); // Another generator's type: an error type here
                Task<Wrapper<int>> GetWrapper();
                Task<Node<int>> GetNode();
                Task<Outer.Page<long>> GetPage();
                unsafe void TakePointers(int*[] pointers);
            }

            [Obsolete("Old")]
            public class Old;

            // A factory with converters for value and reference type arguments
            [JsonConverter(typeof(WrapperConverter))]
            public class Wrapper<T> { }

            public class WrapperConverter : JsonConverterFactory
            {
                public override bool CanConvert(Type typeToConvert) => true;
                public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
                    => null;

                public class StructConverter<T> where T : struct;
                public class ClassConverter<T> where T : class;
            }

            // Expands forever without a depth limit
            [DataContract]
            public class Node<T>
            {
                [DataMember] public Node<List<T>>? Next { get; set; }
            }

            public static class Outer
            {
                [MessagePackObject]
                public class Page<T>
                {
                    [Key(0)] public T? After { get; set; }
                }
            }
            """, allowUnsafe: true);

        // act
        var (outputCompilation, result) = Run(compilation);

        // assert
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        result.Results.Single().Exception.Should().BeNull();
        outputCompilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Where(d => d.Location.SourceTree?.FilePath.EndsWith(SerializationRootsGenerator.HintName) == true)
            .Should().BeEmpty();
        var code = GetGeneratedCode(result);
        code.Should().NotContain("dynamic").And.NotContain("ClassConverter").And.NotContain("GeneratedElsewhere");
        // [Obsolete] without error: true doesn't stop the generated code from naming the type
        code.Should().Contain("ListFormatter<TWriteBuffer, TReadBuffer, global::Demo.Old>();");
        code.Should().Contain("WrapperConverter.StructConverter<global::System.Int32>");
        result.Diagnostics.Should().Contain(d => d.Id == "ALG0005");
    }

    [Fact]
    public void JsonOnlyTypesShouldGetConverterRoots()
    {
        // arrange
        var compilation = CreateCompilation("""
            using System.Text.Json.Serialization;
            using ActualLab.Api;

            namespace Demo;

            public class Dto
            {
                public ApiArray<long> Items { get; set; }
            }

            [JsonSerializable(typeof(Dto))]
            internal partial class AppJsonContext : JsonSerializerContext;
            """);

        // act
        var (_, result) = Run(compilation);

        // assert
        GetGeneratedCode(result).Should()
            .Contain("Keep<global::ActualLab.Api.Internal.ApiArrayJsonConverter.Converter<global::System.Int64>>();");
    }

    [Fact]
    public void OptInTest()
    {
        // arrange
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(
            $"SerializationRootsGeneratorTest_{Guid.NewGuid():N}",
            [CSharpSyntaxTree.ParseText(
                "public interface IService { System.Collections.Generic.List<int> Get(); }", options)],
            MetadataReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        // act
        var (_, result) = Run(compilation, options);

        // assert
        result.Results.Single().GeneratedSources.Should().BeEmpty();
    }

    [Fact]
    public void NoRootsWithoutCodeKeeperTest()
    {
        // arrange
        var compilation = CSharpCompilation.Create(
            $"SerializationRootsGeneratorTest_{Guid.NewGuid():N}",
            [CSharpSyntaxTree.ParseText("public class C { public System.Collections.Generic.List<int> X() => new(); }",
                ParseOptions)],
            GetFrameworkReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        // act
        var (_, result) = Run(compilation);

        // assert
        result.Results.Single().GeneratedSources.Should().BeEmpty();
    }

    // Private methods

    private static CSharpCompilation CreateCompilation(string source, bool allowUnsafe = false)
        => CSharpCompilation.Create(
            $"SerializationRootsGeneratorTest_{Guid.NewGuid():N}",
            [CSharpSyntaxTree.ParseText(source, ParseOptions, "Source0.cs")],
            MetadataReferences,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: allowUnsafe));

    private static (Compilation Compilation, GeneratorDriverRunResult Result) Run(
        CSharpCompilation compilation,
        CSharpParseOptions? parseOptions = null)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new SerializationRootsGenerator().AsSourceGenerator()],
            parseOptions: parseOptions ?? ParseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out _);
        return (outputCompilation, driver.GetRunResult());
    }

    private static List<string> GetUncoveredTypes(GeneratorDriverRunResult result)
        => result.Diagnostics
            .Where(d => d.Id == "ALG0004")
            .Select(d => d.GetMessage().Split('\'')[1])
            .ToList();

    private static string GetGeneratedCode(GeneratorDriverRunResult result)
        => result.Results.Single().GeneratedSources.Single().SourceText.ToString();

    private static void AssertNoErrors(Compilation compilation, GeneratorDriverRunResult result)
    {
        result.Diagnostics
            .Where(x => x.Severity == DiagnosticSeverity.Error)
            .Should().BeEmpty();
        compilation.GetDiagnostics()
            .Where(x => x.Severity == DiagnosticSeverity.Error)
            .Should().BeEmpty();
    }

    private static MetadataReference[] GetFrameworkReferences()
        => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path).StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(path).Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase))
            .Select(path => MetadataReference.CreateFromFile(path))
            .ToArray();

    private static MetadataReference[] GetMetadataReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        paths.Add(typeof(ActualLab.Trimming.CodeKeeper).Assembly.Location);
        paths.Add(typeof(MessagePackObjectAttribute).Assembly.Location);
        paths.Add(typeof(ActualLab.Rpc.IRpcService).Assembly.Location);
        paths.Add(typeof(ActualLab.Interception.IRequiresAsyncProxy).Assembly.Location);
        return paths.Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    }
}
