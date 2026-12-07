# Native AOT and Trimming Support

ActualLab libraries support .NET Native AOT compilation and IL trimming. This guide covers the `CodeKeeper`
infrastructure that prevents the trimmer from removing required code.


## Overview

Fusion's proxies are generated at build time by the source generator, so they need no runtime code
generation. What may still generate code at runtime is:
- the invokers that call a method with the arguments stored in an `ArgumentList`;
- the delegates that create objects or read and write their members, e.g. in serializers and
  Blazor components.

How this code is produced depends on the [RuntimeCodegen mode](#runtimecodegen-modes), and on
Native AOT, any type this code uses has to be preserved. When publishing with AOT or trimming, the
.NET linker may remove code that appears unused at compile time but is needed at runtime. The
`CodeKeeper` infrastructure solves this by using dead-branch references that the trimmer can see
but the runtime never executes.


## RuntimeCodegen Modes

`RuntimeCodegen.Mode` decides how ActualLab builds the delegates it needs at runtime:

| Mode | What ActualLab uses |
|------|---------------------|
| `DynamicMethods` | `DynamicMethod`s, i.e. IL emitted at runtime. The fastest option, but each one is JIT-compiled |
| `InterpretedExpressions` | No dynamic code: precompiled code where it exists, reflection on .NET 8+, and interpreted expression trees as the last resort |
| `CompiledExpressions` | Compiled expression trees |

By default, `Mode` is `RuntimeCodegen.NativeMode`: `DynamicMethods` if the runtime supports dynamic
code, and `InterpretedExpressions` otherwise, e.g. on Native AOT:

<!-- snippet: PartAOT_CheckMode -->
```cs
// DynamicMethods if the runtime supports dynamic code, otherwise InterpretedExpressions
Console.WriteLine($"RuntimeCodegen.NativeMode: {RuntimeCodegen.NativeMode}");
// The mode Fusion uses; it's NativeMode unless you change it
Console.WriteLine($"RuntimeCodegen.Mode: {RuntimeCodegen.Mode}");
```
<!-- endSnippet -->

You can switch to `InterpretedExpressions` on a runtime that has a JIT too, e.g. to make a CoreCLR app
start without generating any code at runtime:

<!-- snippet: PartAOT_SetMode -->
```cs
// Run without dynamic code even where the runtime supports it.
// Set it before any ActualLab code runs: some types read it only once.
RuntimeCodegen.Mode = RuntimeCodegenMode.InterpretedExpressions;
```
<!-- endSnippet -->

### Invokers on client OSes

On client OSes (WebAssembly, Android and iOS; Mac Catalyst counts as iOS), Fusion prefers static
invokers even in the `DynamicMethods` mode. A static invoker is precompiled generic code (`StaticFuncInvokerFactory<...>`,
`StaticActionInvokerFactory<...>`) that calls a method through a typed delegate. It's a bit slower than
an emitted one, but it needs no JIT, which matters for startup time. Fusion falls back to a
`DynamicMethod` or an expression tree only for methods a static invoker can't call: static methods,
methods of value types, methods with by-ref or by-ref-like parameters, and, on Native AOT, methods
whose invoker instantiation wasn't compiled (a proxy's `KeepCode()` roots the ones it needs). The
same is true in the other two modes on any OS.

On every other OS, i.e. on servers and in Windows, macOS and Linux desktop apps,
`ArgumentList.PreferDynamicInvokers` is `true` in the `DynamicMethods` mode, so they get the faster
emitted invokers. You can set it to `false` to get static invokers there too; the change affects
only the invokers created after it. Similarly, the generic `ArgumentListG*<...>` types are used only
in the `DynamicMethods` mode on these OSes (`ArgumentList.UseGenerics`); for Native AOT apps, turn
them off completely with the [`ArgumentList.AllowGenerics` switch](#feature-switches).

### Finding the remaining codegen

`RuntimeCodegen.OnCreateDelegate` is called every time ActualLab builds a constructor delegate or a
property or field accessor delegate at runtime (`ActivatorExt`, `MemberInfoExt`), i.e. at every
place where a precompiled or registered delegate would have avoided the codegen. It doesn't report
`ArgumentList` invokers. Use it to see what's left on the startup path:

<!-- snippet: PartAOT_OnCreateDelegate -->
```cs
// Reports every constructor delegate and property or field accessor delegate
// ActualLab builds at runtime; ArgumentList invokers aren't reported
RuntimeCodegen.OnCreateDelegate = (member, types)
    => Console.WriteLine($"Codegen: {member.DeclaringType}.{member.Name}");
```
<!-- endSnippet -->


## CodeKeeper Infrastructure

### Base CodeKeeper Class

`CodeKeeper` is a static utility that prevents trimming of required code. It uses two
mechanisms: `[DynamicallyAccessedMembers(All)]` preserves metadata, while `typeof(T).GetMembers()` in
a dead branch forces ILC to generate native code (critical for struct generics).

<!-- snippet: PartAOT_CodeKeeperBase -->
```cs
public static class CodeKeeper
{
    // Never evaluates to true at runtime, but compiler can't prove it
    public static readonly bool AlwaysFalse;
    public static readonly bool AlwaysTrue;

    // Extension point for downstream projects
    public static IExtension? Extension { get; set; }

    // Register a type to prevent trimming
    public static void Keep<T>();
    public static void Keep(Type type);
    public static void Keep(string assemblyQualifiedTypeName);

    // Register serializable types
    public static void KeepSerializable<T>();

    public interface IExtension { ... }
}
```
<!-- endSnippet -->

`KeepSerializable<T>()` preserves the MessagePack serialization code for `T`, gated by a feature
switch (see [Feature Switches](#feature-switches)). Serializer packages add their own keep-code
through a `CodeKeeper.IExtension`: `ActualLab.Serialization.MemoryPack` installs
`MemoryPackCodeKeeperExtension`, so MemoryPack code is preserved only in apps that reference that
package. For a `T` it keeps the MemoryPack formatters of `T`, `Option<T>`, `ApiOption<T>`,
`Result<T>` and `UniSerialized<T>`; any other closed generic type the app serializes with
MemoryPack, e.g. `PropertyBag<TSchema>` or `ApiNullable<T>`, needs its own `KeepSerializable` call.

### Extension Architecture

All keepers are static classes with nested `IExtension` interfaces and `Extension` properties.
The old virtual dispatch inheritance chain is replaced by composition in extension implementations.

Each subsystem provides a `ProxyCodeKeeper.IExtension` implementation:

| Class | Purpose |
|-------|---------|
| `ProxyCodeKeeper` | Base proxy and ArgumentList support |
| `RpcProxyCodeKeeperExtension` | RPC serialization, calls, and service infrastructure |
| `CommanderProxyCodeKeeperExtension` | Commander command handlers and contexts |
| `FusionProxyCodeKeeperExtension` | Compute methods and Fusion-specific types |

Extensions compose by triggering each other's static constructors. `FusionProxyCodeKeeperExtension`
creates `CommanderProxyCodeKeeperExtension`, which creates `RpcProxyCodeKeeperExtension`, which
creates `RpcMethodDefCodeKeeperExtension`. Module initializers in each assembly assign the extension
to the corresponding static property at runtime.


## Usage in Native AOT Applications

No manual setup is needed. Module initializers automatically configure the extensions:

<!-- snippet: PartAOT_CompleteExample -->
```cs
#pragma warning disable IL3050

public static async Task Main()
{
    // No CodeKeeper setup needed — module initializers handle it automatically.
    // FusionModuleInitializer sets ProxyCodeKeeper.Extension = new FusionProxyCodeKeeperExtension()
    // RpcModuleInitializer sets MethodDefCodeKeeper.Extension = new RpcMethodDefCodeKeeperExtension()

    // Configure services as usual
    var services = new ServiceCollection()
        .AddLogging(l => l.AddSimpleConsole())
        .AddFusion(fusion => {
            fusion.Rpc.AddWebSocketClient();
            fusion.AddServerAndClient<ITestService, TestService>();
        })
        .AddSingleton(_ => RpcOutboundCallOptions.Default with {
            RouterFactory = methodDef => args => RpcRef.Loopback,
        })
        .BuildServiceProvider();

    // Use services
    var client = services.RpcHub().GetClient<ITestService>();
    var now = await client.GetTime();
}

#pragma warning restore IL3050
```
<!-- endSnippet -->


## Keeping Custom Types

### For Service Methods

Implement `ProxyCodeKeeper.IExtension` to keep application-specific types:

<!-- snippet: PartAOT_CustomCodeKeeperMethods -->
```cs
public class MyAppCodeKeeperExt : ProxyCodeKeeper.IExtension
{
    public void KeepProxy<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TBase,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TProxy>()
        where TBase : IRequiresAsyncProxy
        where TProxy : IProxy
    { }

    public void KeepMethodArgument<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TArg>(
        string name, int index)
    { }

    public void KeepMethodResult<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TUnwrapped>(
        string name)
    {
        if (CodeKeeper.AlwaysTrue)
            return;

        // Keep types used as method results
        CodeKeeper.Keep<MyResult>();

        // Keep serializable types
        CodeKeeper.KeepSerializable<MyDto>();
    }
}
```
<!-- endSnippet -->

### For Proxy Types

If you pre-generate proxy classes, keep them explicitly:

<!-- snippet: PartAOT_CustomCodeKeeperProxy -->
```cs
public class MyAppProxyCodeKeeperExt : ProxyCodeKeeper.IExtension
{
    public void KeepProxy<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TBase,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TProxy>()
        where TBase : IRequiresAsyncProxy
        where TProxy : IProxy
    {
        if (CodeKeeper.AlwaysTrue)
            return;

        // Keep service interface and its generated proxy
        CodeKeeper.Keep<IMyService>();
        CodeKeeper.Keep<MyServiceProxy>();
    }

    public void KeepMethodArgument<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TArg>(
        string name, int index)
    { }

    public void KeepMethodResult<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TUnwrapped>(
        string name)
    { }
}

// Use your custom code keeper extension
// ProxyCodeKeeper.Extension = new MyAppProxyCodeKeeperExt();
```
<!-- endSnippet -->


## How CodeKeeper Works

CodeKeepers use a dead-branch pattern to prevent trimming while avoiding runtime overhead:

<!-- snippet: PartAOT_HowCodeKeeperWorks -->
```cs
public static class MyCodeKeeper
{
    public static void KeepMyType()
    {
        // This condition is always true at runtime, but the compiler can't prove it
        if (CodeKeeper.AlwaysTrue)
            return;

        // This code is never executed, but the trimmer sees the reference
        // and preserves the type
        CodeKeeper.Keep<MyType>();
    }
}
```
<!-- endSnippet -->

The `AlwaysFalse`/`AlwaysTrue` constants use runtime values that the compiler cannot evaluate:

<!-- snippet: PartAOT_AlwaysFalseImplementation -->
```cs
public static readonly bool AlwaysFalse = RandomShared.NextDouble() > 2;
```
<!-- endSnippet -->

Since `AlwaysFalse` is evaluated at runtime, ILC must assume either branch is reachable and generate
code for both.


## Source Generator

The `ActualLab.Generators` proxy source generator emits a static `KeepCode()` method in each generated
proxy. It calls `ProxyCodeKeeper.KeepProxy<TBase, TProxy>()`, `ProxyCodeKeeper.KeepAsyncMethod<TResult, T0, ...>()`,
etc., which makes ILC trace through the entire extension chain and preserve all required types.
Each assembly also gets a single `ActualLabProxyRoots` module initializer that calls `KeepCode()` of every
non-generic proxy behind a single `CodeKeeper.AlwaysFalse` check:

```cs
internal static class ActualLabProxyRoots
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (!CodeKeeper.AlwaysFalse)
            return;

        global::MyApp.ActualLabProxies.ICartServiceProxy.KeepCode();
        global::MyApp.ActualLabProxies.IOrderServiceProxy.KeepCode();
    }
}
```

### Generic Proxies

A generic proxy's `KeepCode()` is a method of the generic proxy class, so the generator can't call it:
only a closed type, like `IRepository<User>`, has code to keep, and the generator doesn't look for the
closed types an app uses. Call it yourself for each closed type the app resolves, e.g. from your own
module initializer:

```cs
internal static class AppRoots
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (!CodeKeeper.AlwaysFalse)
            return;

        MyApp.ActualLabProxies.IRepositoryProxy<User>.KeepCode();
        MyApp.ActualLabProxies.IRepositoryProxy<Order>.KeepCode();
    }
}
```

**Important**: The source generator requires types to be in a namespace. Types declared at the top level
(without a namespace) will be silently skipped.

To skip proxy generation for an assembly, e.g. one that references `ActualLab.Generators` only for
other reasons, define `ACTUALLAB_NO_PROXIES`. It saves the build time the generator spends
inspecting its types; such an assembly gets no generated proxies.

### Serialization Roots

Serializers create the formatter of a closed generic type like `Option<int>`, `List<Moment>` or
`PageRef<long>` with `MakeGenericType`. Native AOT can do that only for instantiations it compiled,
and it compiles none of them for value-type arguments on its own. So `ActualLab.Generators` can
also emit, once per assembly, the code that covers every closed generic type the assembly uses:

- in the signatures of its non-private methods, which include RPC service methods;
- in the data members of its serializable types (`[DataContract]` or `[MessagePackObject]`),
  and of the serializable types those reference;
- in the public members of the types its `JsonSerializerContext`s list;
- in the type arguments of the generic methods its code calls, explicit or inferred, e.g.
  `Kvas.Get<ChatId[]>(...)` or `StateFactory.NewKvasStored<Box<bool>>(...)`. Calls in `.razor`
  `@code` blocks aren't covered: source generators don't see the Razor generator's output.

For each `RpcStream<T>` among these, `T[]` is covered too: the stream sends its items in `T[]` batches.

For MessagePack, it's `ActualLabMessagePackFormatterFactory`: a formatter factory that creates the
formatters of these types with plain constructor calls, registered in MessagePack's
`SourceGeneratedFormatterFactory` from a `[ModuleInitializer]` (MessagePack v4 itself refuses to
close a generic formatter under Native AOT). It covers ActualLab's generic types (`Option<T>`,
`ApiArray<T>`, `PropertyBag<TSchema>`, ...) and MessagePack's own array, `List<T>`,
`Dictionary<TKey, TValue>` and `Nullable<T>`. For an assembly whose contracts use
`ApiArray<UserDto>` and `Option<long>`, it looks like this:

```cs
internal sealed class ActualLabMessagePackFormatterFactory : MessagePackFormatterFactory
{
    public static readonly ActualLabMessagePackFormatterFactory Instance = new();

    [ModuleInitializer]
    internal static void Register()
    {
        var factory = SourceGeneratedFormatterFactory.Instance;
        factory.RegisterHarvested<ApiArray<UserDto>>(Instance);
        factory.RegisterHarvested<Option<long>>(Instance);
    }

    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
        => type == typeof(ApiArray<UserDto>) ? new ApiArrayMessagePackFormatter<TWriteBuffer, TReadBuffer, UserDto>()
            : type == typeof(Option<long>) ? new OptionMessagePackFormatter<TWriteBuffer, TReadBuffer, long>()
            : null;
}
```

Since every formatter is created with `new`, the AOT compiler sees each closed generic type at compile
time. `RegisterHarvested` never replaces a formatter registered for the same type, e.g. by another
assembly or a surrogate, so an explicit registration keeps its precedence. Under the JIT the factory
changes nothing but the moment the formatters get created: without it, MessagePack closes the open
generic formatters ActualLab registers on first use. Roots take effect once their assembly is loaded:
on a miss, MessagePack runs the module initializers of the type and its type arguments only.
For System.Text.Json, `ActualLabSerializationRoots` roots the converters the `[JsonConverter]`
factories of generic types create.

#### Your own generic types

A generic type of yours with a custom formatter gets the same treatment once the assembly declaring
the type maps it:

```cs
[assembly: MessagePackGenericFormatter(typeof(Change<>), typeof(ChangeMessagePackFormatter<,,>))]
```

The formatter must be a public, non-abstract class with a public parameterless constructor, generic
over `TWriteBuffer`, `TReadBuffer` and the type's own type arguments, implementing
`IMessagePackFormatter<TWriteBuffer, TReadBuffer, Change<T>>`. Warning `ALG0006` reports a mapping
that isn't, one declared outside the type's assembly, and conflicting ones.

Mapped types are served by `PrecompiledMessagePackFormatterFactory`, which comes first in
`DefaultMessagePackFormatterFactory.Factories` and `KeyedMessagePackFormatterFactory.Factories`; put it
first in a chain of your own too. It serves them ahead of everything else, including the formatter
MessagePack's source generator registers for a generic `[MessagePackObject]` type, so a mapped type
keeps its formatter's wire layout in every process:

- the roots register the uses they find, and the formatters are created with `new`;
- under the JIT, a use no roots registered is served by closing the formatter with `MakeGenericType`;
- where that fails, it throws `MessagePackSerializationException` rather than letting another
  formatter write a different layout. `PrecompiledMessagePackFormatterFactory.AotInstance` never
  closes formatters at run time: build a chain on it in a test to see what Native AOT will lack.

An app that serves ActualLab's generic types from a factory of its own, e.g. by closing their
formatters with `MakeGenericType`, can put MessagePack's `SourceGeneratedFormatterFactory.AotInstance`
ahead of it: it serves every harvested and explicitly registered closed type without closing anything.

What isn't covered:

- a closed generic type that is serialized but appears in none of the places above, e.g. one
  passed to a serializer directly: use it in a signature or data member, or serve it with a
  formatter factory of your own;
- a closed generic `[MessagePackObject]` type: MessagePack's source generator serves only the ones
  the assembly declaring the type uses in its own `[MessagePackObject]` members or declares with
  `[MessagePackSerializable(typeof(...))]` on a partial class, and its formatters are internal.
  Warning `ALG0005` names the ones to declare there; ActualLab's libraries declare the common ones,
  e.g. `PageRef<string>`, `PageRef<int>`, `PageRef<long>` and `PageRef<Guid>`;
- types the generated code can't name: `dynamic`, pointers, file-local types, the types of
  other source generators, and `[Obsolete(error: true)]` types.

The roots are opt-in: only an app needs them, and only in the assemblies that declare its contracts
and serializable types. Define `ACTUALLAB_SERIALIZATION_ROOTS` there; ActualLab's own libraries do.
`ACTUALLAB_NO_PROXIES`, on the other hand, turns proxy generation off for an assembly. Both go to
`DefineConstants`:

```xml
<PropertyGroup>
  <DefineConstants>$(DefineConstants);ACTUALLAB_SERIALIZATION_ROOTS</DefineConstants>
</PropertyGroup>
```

The `NativeAotFull` sample shows the same roots written by hand, one file per serializer in its
[`Roots`](https://github.com/ActualLab/Fusion/tree/master/samples/NativeAotFull/Roots) folder:
`MessagePackRoots.cs` and `SystemJsonRoots.cs` mirror what the generator emits, while
`MemoryPackRoots.cs`, `NerdbankRoots.cs` and `NewtonsoftJsonRoots.cs` show what these serializers
need, since the generator doesn't cover them.

### System.Text.Json

Apps that disable reflection-based System.Text.Json, which Native AOT and trimmed apps do by default,
need source-generated metadata for every type the `json5` RPC formats, and `SystemJsonSerializer`
in general, serialize. On .NET 8+, `SystemJsonSerializer.TypeInfoResolver` collects it: ActualLab's
libraries add their contexts there, which cover primitives and their own types, and an app adds its
own one at startup:

```cs
[JsonSerializable(typeof(Option<int>))]
[JsonSerializable(typeof(OrderDto))]
public sealed partial class AppJsonContext : JsonSerializerContext;

SystemJsonSerializer.TypeInfoResolver.Add(AppJsonContext.Default);
```

Add it before the types it covers are first serialized: System.Text.Json caches each lookup,
including a failed one. `SystemJsonSerializer`'s default options try these contexts first and fall
back to reflection only where it's enabled. If you replace `SystemJsonSerializer.DefaultOptions`,
set `TypeInfoResolver = SystemJsonSerializer.CreateDefaultTypeInfoResolver()` to keep them.

In an assembly that defines `ACTUALLAB_SERIALIZATION_ROOTS` and declares a `JsonSerializerContext`
listing a type its RPC calls carry (a parameter or result type, or one reachable from them; primitives
don't count), `ActualLab.Generators` checks the RPC service methods it declares: warning `ALG0004` names each type
they take or return that no context covers, either this assembly's own or one of a referenced
assembly that defines `ACTUALLAB_SERIALIZATION_ROOTS` too. A type counts as covered when a context
lists it or it's reachable from a listed type through public properties, fields, element types or
type arguments; the type arguments of a type with its own `[JsonConverter]` aren't, since its
converter serializes them. The check doesn't verify that the context is added to
`SystemJsonSerializer.TypeInfoResolver`.

To exclude a type from the check, e.g. because the app never sends it over the json5 formats,
list it in an assembly-level `IgnoreJsonCoverage` attribute; an open generic type excludes each of
its closed types:

```cs
[assembly: IgnoreJsonCoverage(typeof(LegacyDto), typeof(Box<>))]
```

## Project Configuration

### Enable AOT Publishing

In your `.csproj`:

```xml
<PropertyGroup>
    <PublishAot>true</PublishAot>
</PropertyGroup>
```

### Suppress Trimming Warnings

For code that uses reflection intentionally:

<!-- snippet: PartAOT_SuppressWarnings -->
```cs
[UnconditionalSuppressMessage("Trimming", "IL2026",
    Justification = "Types are preserved by CodeKeeper")]
[UnconditionalSuppressMessage("Trimming", "IL3050",
    Justification = "Types are preserved by CodeKeeper")]
public static void MyMethod() { }
```
<!-- endSnippet -->

### DynamicallyAccessedMembers

For generic parameters that need reflection:

<!-- snippet: PartAOT_DynamicallyAccessedMembers -->
```cs
public static void ProcessType<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] T>()
{
    // T's members are preserved by the trimmer
}
```
<!-- endSnippet -->


## Feature Switches

ActualLab libraries expose [feature switches](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/trimming-options#trimming-framework-library-features)
that let you trim away optional code paths. All of them are **on by default**; disable the ones your
app never uses to reduce the published binary size.

| Switch | Default | Effect when disabled |
|--------|---------|----------------------|
| `ArgumentList.AllowGenerics` | `true` | `ArgumentList` stops using generic `ArgumentListG*<...>` implementations, so they can be trimmed away |
| `MessagePackByteSerializer.IsEnabled` | `true` | `CodeKeeper.KeepSerializable<T>()` stops preserving MessagePack serialization code |

**For Native AOT apps, it's highly recommended to set `ArgumentList.AllowGenerics` to `false`.**
The generic `ArgumentListG*<...>` types are used only in the `DynamicMethods` mode (see
[Invokers on client OSes](#invokers-on-client-oses)), so a Native AOT app never creates them. But
ILC can't know that at build time, so without the switch it compiles every `ArgumentListG*<...>`
instantiation the app's service methods may need, along with the code that creates and reads them.
With the switch off and `Trim="true"`, ILC removes the code that creates them (`ArgumentList.New`)
and the branch of every static invoker that reads them. A generated proxy still has an
`args is ArgumentListG*<...>` check per method, which the switch doesn't remove. But nothing
allocates these types anymore, so ILC compiles none of their virtual methods (`Get<T>`, `Set<T>`,
`Read`, `Write`, `GetInvoker`, ...), and that is nearly all of their code. That's what reduces the
amount of code in the binary, and it leaves fewer generic instantiations to root.

The serializer switch matters for RPC: `KeepSerializable<T>()` preserves MessagePack serialization
code for every registered type, since the default RPC formats (`msgpack*`) use it. If your app uses
only other formats (e.g. only `mempack*` from `ActualLab.Serialization.MemoryPack`), disable it to
drop that keep-code. The `MemoryPackByteSerializer.IsEnabled` switch was removed in v16: MemoryPack
keep-code now exists only if you reference `ActualLab.Serialization.MemoryPack`.

To disable a switch, add a trimmed `RuntimeHostConfigurationOption` to your `.csproj`:

```xml
<ItemGroup>
    <RuntimeHostConfigurationOption
        Include="ArgumentList.AllowGenerics"
        Value="false"
        Trim="true" />
</ItemGroup>
```

`Trim="true"` makes the value a compile-time constant for the trimmer, so the disabled branches are
removed from the output. This requires .NET 9+: the switches are declared with
`[FeatureSwitchDefinition]`, which older trimmers ignore. You can also flip a switch at runtime (without the trimming benefit) via
`AppContext.SetSwitch(...)` before any ActualLab code runs.


## ArgumentList Support

`ArgumentList` requires special handling because it uses generic types based on argument count:

<!-- snippet: PartAOT_ArgumentListSupport -->
```cs
// These types are auto-generated and need preservation
var l0 = ArgumentList.New();                    // ArgumentList0
var l2 = ArgumentList.New(1, "s");              // ArgumentListS2 or ArgumentListG2<int, string>
var l10 = ArgumentList.New(0, 1, 2, 3, 4, 5, 6, 7, 8, 9);  // ArgumentListS10 or ArgumentListG10<...>
```
<!-- endSnippet -->

The `ArgumentListCodeKeeper` (invoked through `ProxyCodeKeeper`) preserves these types:

```cs
public void KeepArgumentListArgument<T>()
{
    // Keeps Get<T> and Set<T> of every ArgumentListS* type
}
```


## Limitations

1. **No `System.Reflection.Emit`**: Native AOT can't emit code at runtime, so proxies must be
   generated at build time by the source generator, and ActualLab runs in the
   `InterpretedExpressions` mode there.

2. **Expression tree limitations**: Some complex expressions may not work in interpreted mode.
   Test your application in AOT mode during development.

3. **Serialization**: All serialized types must be annotated with appropriate attributes
   (`[DynamicallyAccessedMembers]`, `[MessagePackObject]`, `[MemoryPackable]` if you use MemoryPack, etc.)

4. **Namespace requirement**: Service types and their implementations must be declared inside
   a namespace for the proxy source generator to produce output.


## Best Practices

1. **Use the source generator**: Reference `ActualLab.Generators` as an analyzer in your project.
   It automatically generates proxy types and `KeepCode()` module initializers.

2. **Use FusionProxyCodeKeeperExtension**: It includes all subsystems (Commander, RPC, Fusion).
   Only create a custom extension if you need to add application-specific types.

3. **Test in AOT mode**: Run `dotnet publish -c Release` and test the AOT binary regularly
   during development to catch trimming issues early. The `NativeAotFull` sample does this for
   Fusion itself: it round-trips the types that are sensitive to trimming over every wire format.

4. **Annotate serializable types**: Use `[DynamicallyAccessedMembers]` or serialization attributes
   on all types that may be serialized/deserialized.

5. **Check RuntimeCodegen.Mode**: If your code behaves differently based on the codegen mode,
   log it at startup for easier debugging.


## Related Topics

- [NativeAotQuirks](https://github.com/ActualLab/NativeAotQuirks) - Test project documenting Native AOT
  code generation, trimming, and type retention quirks. The `CodeKeeper` approach is based on findings
  from this project.
- [Serialization](./PartS.md) - Type annotations for serialization
- [Interceptors and Proxies](./PartAP.md) - Proxy generation details
