using System.Reflection;
using ActualLab.Rpc;
using ActualLab.Tests.Rpc;

namespace ActualLab.Tests;

public enum RpcTestTransport
{
    // RpcTestClient channel pairs in a single container
    InMemory = 0,
    WebSocket,
    Http,
    // RpcPeerConnectionKind.Loopback / Local in a single container
    Loopback,
    Local,
}

public sealed record RpcTestHostOptions
{
    public RpcTestTransport Transport { get; init; } = RpcTestTransport.InMemory;
    public string WireFormat { get; init; } = RpcTestFormats.Default;
    public ImmutableList<RpcWireFormat> WireFormats { get; init; } = RpcTestFormats.Catalog;
    public ImmutableHashSet<string> BackendOnlyFormatKeys { get; init; } = ImmutableHashSet<string>.Empty;
    public bool ExposeBackend { get; init; }
    public bool RequireReconnectProof { get; init; } = true;
    public bool UseHttps { get; init; }
    public bool UseTestClock { get; init; }
    // Client-side frame delayer of the WebSocket and Http transports
    public Func<RpcFrameDelayer?>? FrameDelayerFactory { get; init; } = () => RpcFrameDelayers.Delay(1);
    // Where the web host looks for API controllers (WebSocket, Http, Loopback and Local transports)
    public Assembly? ControllerAssembly { get; init; }
    public TestLogOptions Log { get; init; } = TestLogOptions.Default;

    public bool IsSingleContainer => Transport is not (RpcTestTransport.WebSocket or RpcTestTransport.Http);
    public RpcPeerConnectionKind ConnectionKind => Transport switch {
        RpcTestTransport.Loopback => RpcPeerConnectionKind.Loopback,
        RpcTestTransport.Local => RpcPeerConnectionKind.Local,
        _ => RpcPeerConnectionKind.Remote,
    };
}
