using System.Reflection;
using ActualLab.Fusion.Client.Internal;
using ActualLab.Interception;
using ActualLab.Interception.Internal;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;
using ActualLab.Serialization.Internal;
using MessagePack;
using System.Text.Json.Serialization;
using static System.Console;
using ActualLab.Compliance;

[assembly: MessagePackGenericFormatter(typeof(Tagged<>), typeof(TaggedMessagePackFormatter<,,>))]

AppDomain.CurrentDomain.UnhandledException += (_, args) => {
    Error.WriteLine($"UNHANDLED: {args.ExceptionObject}");
    Error.Flush();
};
AppDomain.CurrentDomain.FirstChanceException += (_, args) => {
    Error.WriteLine($"FCE: {args.Exception.GetType().Name}: {args.Exception.Message}");
    Error.Flush();
};

// E.g. "msgpack6c" (the default), "msgpack6", "json5", "json5np" - the built-in formats.
// NativeAotFull shows the other serializers.
var format = args.Length > 0 ? args[0] : RpcDefaultWireFormats.MessagePackV6C.Key;
WriteLine($"RPC wire format: {format}");
WriteLine($"RuntimeCodegen.Mode: {RuntimeCodegen.Mode}");
WriteLine($"ArgumentList.UseGenerics: {ArgumentList.UseGenerics}");
var l0 = ArgumentList.New();
var l2 = ArgumentList.New(1, "s");
var l10 = ArgumentList.New(0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
var m0 = typeof(Invoker).GetMethod(nameof(Invoker.Format0), BindingFlags.Public | BindingFlags.Static)!;
var m2 = typeof(Invoker).GetMethod(nameof(Invoker.Format2), BindingFlags.Public | BindingFlags.Static)!;
var m10 = typeof(Invoker).GetMethod(nameof(Invoker.Format10), BindingFlags.Public | BindingFlags.Static)!;
WriteLine(l0.GetInvoker(m0).Invoke(null, l0));
WriteLine(l2.GetInvoker(m2).Invoke(null, l2));
WriteLine(l10.GetInvoker(m10).Invoke(null, l10));
WriteLine($"ArgumentList.PreferDynamicInvokers: {ArgumentList.PreferDynamicInvokers}");
// GetInvoker tries these first unless PreferDynamicInvokers is set; proxy keep-code roots their instantiations
foreach (var serviceType in new[] { typeof(IRpcSystemCalls), typeof(IRpcComputeSystemCalls), typeof(ITestService) }) {
    var methods = serviceType.GetMethods();
    var missing = methods.Where(m => StaticInvokerFactory.TryCreate(m) is null).Select(m => m.Name).ToList();
    var suffix = missing.Count == 0 ? "" : $", missing: {string.Join(", ", missing)}";
    WriteLine($"{serviceType.Name}: {methods.Length - missing.Count}/{methods.Length} static invokers{suffix}");
}
// The invoker RPC actually uses must be the static one, i.e. a closure of the same type as TryCreate's
var okMethod = typeof(IRpcSystemCalls).GetMethod(nameof(IRpcSystemCalls.Ok))!;
var okInvoker = new MethodDef(typeof(IRpcSystemCalls), okMethod).ArgumentListInvoker;
var okStaticInvokerType = StaticInvokerFactory.TryCreate(okMethod)?.Target?.GetType();
var isOkInvokerStatic = okStaticInvokerType is not null && okInvoker.Target?.GetType() == okStaticInvokerType;
WriteLine($"IRpcSystemCalls.Ok uses a static invoker: {isOkInvokerStatic}");

// AotInstance never closes a formatter at run time: only the roots' module initializer could register this use,
// and it must have run before Main
var aotSerializer = new MessagePackByteSerializer(MessagePackByteSerializer.DefaultOptions with {
    Resolver = MessagePackByteSerializer.NewResolver(new AotChain()),
});
using (var buffer = aotSerializer.Write(new Tagged<int>(42, "ignored")))
    WriteLine($"Tagged<int> via AotInstance: {Convert.ToHexString(buffer.WrittenSpan)}");
// No signature uses RpcStream<long>, so no roots cover it: it must fail loudly rather than get another layout
try {
    MessagePackByteSerializer.Default.Write(new RpcStream<long>(), typeof(RpcStream<long>)).Dispose();
    WriteLine("RpcStream<long> without roots: serialized");
}
catch (Exception e) {
    WriteLine($"RpcStream<long> without roots: {e.GetType().Name}: {e.Message}");
}

SystemJsonSerializer.TypeInfoResolver.Add(AppJsonContext.Default);
var services = new ServiceCollection()
    .AddLogging(l => {
        l.SetMinimumLevel(LogLevel.Debug);
        l.AddSimpleConsole();
        l.AddSanitizingLoggerFactory();
    })
    .AddFusion(fusion => {
        fusion.Rpc.ConfigureWireFormats(f => f.DefaultFormat = f[format]);
        fusion.Rpc.AddWebSocketClient();
        // .AddDistributedService can't be used w/ a router returning Loopback connection for it (see below)
        fusion.AddServerAndClient<ITestService, TestService>();
    })
    .AddSingleton(_ => RpcOutboundCallOptions.Default with {
        RouterFactory = methodDef => args => RpcRef.Loopback,
    })
    .BuildServiceProvider();

var client = services.RpcHub().GetClient<ITestService>();
for (var i = 0; i < 5; i++) {
    Out.WriteLine("Calling GetTime()...");
    var now = await client.GetTime();
    Out.WriteLine($"GetTime() -> {now}");
    await TickSource.Default.WhenNextTick();
}
for (var i = 0; i < 5; i++) {
    var now = await client.GetTimeComputed();
    Out.WriteLine($"GetTimeComputed() -> {now}");
    await TickSource.Default.WhenNextTick();
}
var hello = await client.OnSayHello(new SayHelloCommand("AOT"));
Out.WriteLine($"OnSayHello() -> {hello}");
var presence = await client.GetPresence(Presence.Online);
Out.WriteLine($"GetPresence(Online) -> {presence}");
var tagged = await client.GetTagged(5);
Out.WriteLine($"GetTagged(5) -> {tagged}");
var numbers = new List<int>();
await foreach (var number in await client.GetNumbers(5))
    numbers.Add(number);
Out.WriteLine($"GetNumbers(5) -> {string.Join(", ", numbers)}");

public static class Invoker
{
    public static string Format0()
        => "Format0";
    public static string Format2(int i, string s)
        => $"Format2: {i}, {s}";
    public static string Format10(int i0, int i1, int i2, int i3, int i4, int i5, int i6, int i7, int i8, int i9)
        => $"Format10: {i0}, {i1}, {i2}, {i3}, {i4}, {i5}, {i6}, {i7}, {i8}, {i9}";
}

public interface ITestService : IComputeService
{
    public Task<Moment> GetTime(CancellationToken cancellationToken = default);

    [ComputeMethod(AutoInvalidationDelay = 1)]
    public Task<Moment> GetTimeComputed(CancellationToken cancellationToken = default);

    public Task<Presence> GetPresence(Presence presence, CancellationToken cancellationToken = default);
    public Task<Tagged<int>> GetTagged(int value, CancellationToken cancellationToken = default);
    public Task<RpcStream<int>> GetNumbers(int count, CancellationToken cancellationToken = default);

    [CommandHandler]
    public Task<string> OnSayHello(SayHelloCommand command, CancellationToken cancellationToken = default);
}

// NativeAOT has no reflection-based System.Text.Json, so the json5 formats need the metadata
// of the types the RPC calls carry; ActualLab's own types (e.g. Moment) and primitives are covered already
[JsonSerializable(typeof(SayHelloCommand))]
[JsonSerializable(typeof(Tagged<int>))]
[JsonSerializable(typeof(RpcStream<int>))]
[JsonSerializable(typeof(Presence))]
public sealed partial class AppJsonContext : JsonSerializerContext;

[MessagePackObject(true)]
public sealed partial record SayHelloCommand(
    [property: Key(0)] string Name
) : ICommand<string>;

public class TestService : ITestService
{
    public virtual Task<Moment> GetTime(CancellationToken cancellationToken = default)
        => Task.FromResult(Moment.Now);

    public virtual Task<Moment> GetTimeComputed(CancellationToken cancellationToken = default)
        => Task.FromResult(Moment.Now);

    public virtual Task<string> OnSayHello(SayHelloCommand command, CancellationToken cancellationToken = default)
        => Task.FromResult($"Hello, {command.Name}");

    public virtual Task<Presence> GetPresence(Presence presence, CancellationToken cancellationToken = default)
        => Task.FromResult(presence);

    public virtual Task<Tagged<int>> GetTagged(int value, CancellationToken cancellationToken = default)
        => Task.FromResult(new Tagged<int>(value, "server"));

    public virtual Task<RpcStream<int>> GetNumbers(int count, CancellationToken cancellationToken = default)
        => Task.FromResult(RpcStream.New(Enumerable.Range(0, count)));
}

// An enum used only as an RPC argument and result: MessagePack's source generator emits no formatter for it
public enum Presence { Offline, Online }

// A generic [MessagePackObject] type with a formatter of its own, mapped above: MessagePack's source generator
// registers a formatter with another layout for it, and PrecompiledMessagePackFormatterFactory must win
[MessagePackObject]
public sealed partial record Tagged<T>(
    [property: Key(0)] T Value,
    [property: Key(1)] string Tag);

// Writes the bare value; the tag a reader gets tells which formatter read it
public sealed partial class TaggedMessagePackFormatter<TWriteBuffer, TReadBuffer, T>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, Tagged<T>>
{
    private IMessagePackFormatter<TWriteBuffer, TReadBuffer, T> _formatter = null!;

    public void Initialize(MessagePackFormatterResolver resolver)
        => _formatter = resolver.GetFormatter<TWriteBuffer, TReadBuffer, T>();

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, Tagged<T> value)
        => _formatter.Serialize(ref buffer, ref state, value.Value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref Tagged<T> value)
    {
        var item = default(T)!;
        _formatter.Deserialize(ref buffer, ref state, ref item);
        value = new Tagged<T>(item, "custom formatter");
    }
}

public sealed class AotChain : MessagePackFormatterFactory
{
    private static readonly MessagePackFormatterFactory[] Factories = [
        PrecompiledMessagePackFormatterFactory.AotInstance,
        DefaultMessagePackFormatterFactory.Instance,
    ];

    public override object? CreateFormatter<TWriteBuffer, TReadBuffer>(Type type)
        => Factories.Select(f => f.CreateFormatter<TWriteBuffer, TReadBuffer>(type)).FirstOrDefault(f => f is not null);

    public override object? CreateFormatter(Type writeBufferType, Type readBufferType, Type valueType)
        => Factories.Select(f => f.CreateFormatter(writeBufferType, readBufferType, valueType))
            .FirstOrDefault(f => f is not null);
}
