# Migrating from v16.1 to v16.2

v16.2 moves Fusion to MessagePack for C# v4, on every target framework: .NET Standard and
.NET 5-7 used MessagePack 2.x, .NET 8+ used 3.x. MessagePack v4 has new formatter and resolver
APIs, so custom formatters and resolvers must be ported. The wire format doesn't change.

## Compatibility

- **MessagePack payloads are compatible both ways.** MessagePack v4 writes the bytes v3 wrote,
  and Fusion's resolvers accept nil in non-nullable members and missing required members, as v3
  did, so v16.1 peers and stored MessagePack data keep working. The bytes differ only in the key
  order of map-form (`[MessagePackObject(true)]`) types with inherited members, e.g. `SessionInfo`:
  v4 writes the base type's members first, and readers match keys by name.
- **Object construction differs** where the payload omits a member: v4 reads an `init` member it
  doesn't find as `default`, not its initializer, and fills a collection created by a member
  initializer instead of replacing it (see MessagePack's guide).
- **On .NET Standard and .NET 5-8**, MessagePack v4 (built for .NET Standard there) brings `System.Collections.Immutable` and
  `System.IO.Pipelines` 8.0+ and `System.Text.Json` 8.0.5+.
- **`ActualLab.Rpc.TypeScript.Generator`** loads your contracts with its own MessagePack, so use the
  generator package of the same Fusion version.

## SignalR and MagicOnion

A process loads a single `MessagePack.dll`, and libraries built on MessagePack 2.x or 3.x fail next to v4
with `MissingMethodException`:

- **SignalR's MessagePack hub protocol** (`Microsoft.AspNetCore.SignalR.Protocols.MessagePack`) is built on
  MessagePack 2.x. Copy [`MessagePackV4HubProtocol`](https://github.com/ActualLab/Fusion.Samples/blob/master/src/RpcBenchmark/Shared/MessagePackV4HubProtocol.cs) into your app: it's aspnetcore's `messagepack` hub
  protocol ported to v4. Register it instead of `AddMessagePackProtocol()`, on the server:

  ```cs
  services.AddSignalR()
      .Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHubProtocol, MessagePackV4HubProtocol>());
  ```

  and on the client:

  ```cs
  var builder = new HubConnectionBuilder().WithUrl(url);
  builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHubProtocol, MessagePackV4HubProtocol>());
  var connection = builder.Build();
  ```

  The message envelope is unchanged, but arguments are serialized with your MessagePack v4 options (by default
  `MessagePackByteSerializer.DefaultOptions`) rather than the stock protocol's contractless resolver, so
  update the server and its clients together.
- **MagicOnion** (7.12.0) is built on MessagePack 3.x and has no workaround yet: keep the services that
  use it on Fusion v16.1 until MagicOnion supports MessagePack v4.

## Step 1: Port your MessagePack formatters and resolvers

MessagePack's [migration guide](https://github.com/Cysharp/MessagePack-CSharp/blob/master/doc/migrating_v3-v4.md)
covers your own formatters, resolvers and `[Union]` attributes (now `[UnionTag]`). What changes in
Fusion's own API:

| Before | Now |
|--------|-----|
| `DefaultMessagePackResolver` | `DefaultMessagePackFormatterFactory`: add your factories to its `Factories` |
| `DefaultMessagePackResolver.Resolvers` | `DefaultMessagePackFormatterFactory.Factories` |
| `DefaultMessagePackResolver.Formatters` | MessagePack's `SourceGeneratedFormatterFactory.Instance.RegisterOpenGeneric(...)` |
| `KeyedMessagePackResolver` / `StringKeyMessagePackResolver` | `KeyedMessagePackFormatterFactory` / `StringKeyMessagePackFormatterFactory` |
| `MessagePackByteSerializer.DefaultResolver` (an `IFormatterResolver`) | the same property, now a `MessagePackFormatterResolver`; `NewResolver(factory)` creates one with Fusion's settings |
| `XxxMessagePackFormatter` / `XxxMessagePackFormatter<T>` | `XxxMessagePackFormatter<TWriteBuffer, TReadBuffer>` / `<TWriteBuffer, TReadBuffer, T>` |

Also:

- **Formatters of generic types.** MessagePack's source generator doesn't register a type-level
  `[MessagePackFormatter]` of a generic type, so ActualLab's generic types (`Option<T>`,
  `ApiArray<T>`, `PropertyBag<TSchema>`, ...) lost the attribute: their formatters are registered
  with `SourceGeneratedFormatterFactory`, so every MessagePack chain built on
  `MessagePackFormatterFactory.Default` serves them, not only Fusion's serializer
  (`DefaultAot` doesn't close generic formatters, see [Step 3](#step-3-nativeaot)).
- **Your own generic `[MessagePackObject]` types with a custom formatter**: don't register that formatter
  with `RegisterOpenGeneric`. The source generator registers its own formatter for such a type, and that
  one wins, so the wire layout silently changes. Map them in the assembly declaring them with
  `[assembly: MessagePackGenericFormatter(typeof(Change<>), typeof(ChangeMessagePackFormatter<,,>))]`:
  `PrecompiledMessagePackFormatterFactory` then serves them ahead of the generated formatter, and
  `ACTUALLAB_SERIALIZATION_ROOTS` in the assemblies that use them makes that work under NativeAOT
  (see [Your own generic types](../PartAOT.md#your-own-generic-types)).
- **`RpcStream<T>`** lost `[MessagePackObject(true)]`: `RpcStreamMessagePackFormatter` serves it now,
  so the serialization roots cover it under NativeAOT. Its wire format doesn't change. A use no roots
  registered is closed with `MakeGenericType`, and where that fails (NativeAOT) it throws
  `MessagePackSerializationException` instead of being written in another layout.
- **An exception your formatter throws** reaches the caller as is: MessagePack v4 doesn't wrap it in
  `MessagePackSerializationException`, as v3 did. Wrap it yourself where callers catch that type.
- **`ApiList<T>`, `ApiSet<T>` and `ApiMap<TKey, TValue>`** lost `[MessagePackObject]`: with it,
  MessagePack v4 serializes a collection as an object. They are still written as an array or a map.
- **A type MessagePack can't serialize** throws `InvalidOperationException` (was
  `MessagePackSerializationException`).
- **Keyed MessagePack** (`msgpack6k` / `msgpack6ck`) no longer reflects into MessagePack's
  internals: `StringKeyObjectMessagePackFormatter` writes the maps v3 wrote, keyed by member name.
  It follows v3's rules, so one behavior differs from the default format: a constructor parameter
  whose key is absent gets the default of its member's type (as in v3), while MessagePack v4's
  generated formatters pass the parameter's declared default.

## Step 2: `Ulid` needs a formatter of your own

`Ulid.MessagePack` is built for MessagePack v2 and doesn't work with v4. To send `Ulid` with
MessagePack, add a formatter that writes the same 16-byte binary, and a factory that serves it:

```cs
public sealed partial class UlidMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Ulid>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    { }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Ulid value)
    {
        Span<byte> bytes = stackalloc byte[16];
        value.TryWriteBytes(bytes);
        buffer.WriteBinary(bytes);
    }

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Ulid value)
        => value = new Ulid(buffer.ReadBinary());
}

// MessagePack's source generator adds the Type-based overload to a partial factory
public sealed partial class UlidMessagePackFormatterFactory : MessagePackFormatterFactory
{
    public static readonly UlidMessagePackFormatterFactory Instance = new();

#if NET9_0_OR_GREATER
    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
#else
    public object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
        where TWriteBuffer : struct, IWriteBuffer
        where TReadBuffer : struct, IReadBuffer
#endif
        => type == typeof(Ulid) ? new UlidMessagePackFormatter<TWriteBuffer, TReadBuffer>() : null;
}
```

Register it at startup, before the first `Ulid` is serialized &ndash; the resolvers cache the
formatter of each type on first use:

```cs
// using ActualLab.Serialization.Internal;
DefaultMessagePackFormatterFactory.Factories = [
    UlidMessagePackFormatterFactory.Instance, .. DefaultMessagePackFormatterFactory.Factories];
```

## Step 3: NativeAOT

MessagePack v4 doesn't close generic formatters under NativeAOT, and only its .NET 9+ build creates
formatters without `MakeGenericType`, so NativeAOT with MessagePack needs .NET 9+. `ACTUALLAB_SERIALIZATION_ROOTS`
now makes `ActualLab.Generators` emit a formatter factory for the closed generic types an assembly
uses. A closed generic `[MessagePackObject]` type is served only by the assembly declaring it:
warning `ALG0005` names the ones to declare there with `[MessagePackSerializable(typeof(...))]`
(see [Serialization Roots](../PartAOT.md#serialization-roots)).
