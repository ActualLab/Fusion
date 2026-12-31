using ActualLab.Fusion.Tests.Services;
using ActualLab.Rpc;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Tests;
using ActualLab.Tests.Rpc;

namespace ActualLab.Fusion.Tests.TypeScriptRpc;

[RequiresNode]
public class TypeScriptRpcE2ETest(ITestOutputHelper @out) : RpcTestBase(@out)
{
    private const string Script = "e2e/ts-dotnet-e2e.ts";

    protected override void ConfigureServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureServices(services, isClient);

        if (isClient)
            return;

        var rpc = services.AddRpc();
        rpc.AddServer<ITypeScriptTestService, TypeScriptTestService>();
        rpc.AddServer<IServerControlService, ServerControlService>();
        rpc.AddServer<IReconnectMatrixRpcTester, ReconnectMatrixRpcTester>();

        var fusion = services.AddFusion();
        fusion.AddService<ITypeScriptTestComputeService, TypeScriptTestComputeService>(RpcServiceMode.Server);
        fusion.AddService<IReconnectMatrixTester, ReconnectMatrixTester>(RpcServiceMode.Server);

        // Logs every call the server gets and makes, so a failed scenario shows both sides
        var diagnosticsOptions = RpcDiagnosticsOptions.Default;
        services.AddSingleton(_ => diagnosticsOptions with {
            CallLoggerFactory = (peer, log, _) => new RpcCallLogger(peer, log, LogLevel.Information) {
                Filter = diagnosticsOptions.CallLoggerFactory.Invoke(peer, log, LogLevel.Information).Filter,
            },
        });
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task BasicTypes(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("basic-types", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task ErrorPropagation(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("error-propagation", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task OverloadResolution(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("overload-resolution", format);
    }

    [Trait("Category", "Smoke")]
    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task ComputeInvalidation(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("compute-invalidation", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    [Slow]
    public async Task StreamNoReconnect(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("stream-no-reconnect", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task StreamUnwritableItem(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("stream-unwritable-item", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task ServerStreamPump(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("server-stream-pump", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task ClientStreamPump(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("client-stream-pump", format);
    }

    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    [Stress]
    public async Task AutoReconnection(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("auto-reconnect", format);
    }

    // Cross-language guard for Bug 3 ($sys.Reconnect:3).
    // TS client must not cause the .NET server to invoke a long-running call
    // twice when the WebSocket bounces while the call is in flight. This
    // verifies both wire paths that TS and .NET exchange for
    // `Dictionary<int, byte[]>`: JSON (System.Text.Json object with base64
    // values) and MessagePack (map<int, bin>).
    [Theory]
    [InlineData("json5")]
    [InlineData("json7")]
    [InlineData("msgpack6")]
    [InlineData("msgpack6c")]
    [InlineData("msgpack7")]
    [InlineData("msgpack7c")]
    public async Task ReconnectNoDuplicate(string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario("reconnect-no-duplicate", format, TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task ReconnectionTorture()
    {
        WireFormat = "json5";
        await using var _ = await WebHost.Serve();
        await RunScenario("reconnection-torture", "json5", TimeSpan.FromSeconds(60));
    }

    // Disconnect/Reconnect lifecycle matrix — TS client ↔ .NET server.
    // Mirrors FusionRpcReconnectionMatrixTest (F1..F6) and RpcReconnectionMatrixTest (R1..R3)
    // in pure .NET — see plans/sleepy-purring-porcupine.md for the matrix definition.
    [Theory]
    [InlineData("F1")]
    [InlineData("F2")]
    [InlineData("F3")]
    [InlineData("F4")]
    [InlineData("F5")]
    [InlineData("F6")]
    [InlineData("R1")]
    [InlineData("R2")]
    [InlineData("R3")]
    [Stress]
    public async Task ReconnectMatrix(string cell)
    {
        WireFormat = "json5";
        await using var _ = await WebHost.Serve();
        await RunScenario($"reconnect-matrix:{cell}", "json5", TimeSpan.FromSeconds(30));
    }

    // The cells where the client keeps a result (F5) or learns the server forgot it (F6),
    // on the binary formats: the $sys.Reconnect reply carries the unknown call ids as msgpack bin.
    [Theory]
    [InlineData("F5", "msgpack6")]
    [InlineData("F5", "msgpack6c")]
    [InlineData("F6", "msgpack6")]
    [InlineData("F6", "msgpack6c")]
    [Stress]
    public async Task ReconnectMatrixBinary(string cell, string format)
    {
        WireFormat = format;
        await using var _ = await WebHost.Serve();
        await RunScenario($"reconnect-matrix:{cell}", format, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task ServerRestart()
    {
        WireFormat = "json5";
        ServerControlService.Reset();

        var serving = await WebHost.Serve();
        var tsTask = RunScenario("server-restart", "json5", TimeSpan.FromSeconds(30));

        await ServerControlService.WhenRestartRequested;
        await serving.DisposeAsync();

        await Task.Delay(200);
        serving = await WebHost.Serve();

        try {
            await tsTask;
        }
        finally {
            await serving.DisposeAsync();
        }
    }

    private Task RunScenario(string scenario, string format, TimeSpan? timeout = null)
    {
        var serverUrl = $"ws://127.0.0.1:{WebHost.ServerUri.Port}/rpc/ws";
        var ts = new TypeScriptRunner(Out);
        return ts.RunScenario(Script, scenario,
            new Dictionary<string, string> {
                ["RPC_SERVER_URL"] = serverUrl,
                ["RPC_FORMAT"] = format,
            },
            timeout);
    }
}
