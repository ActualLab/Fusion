#if NETCOREAPP
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using ActualLab.Rpc;
using ActualLab.Rpc.Internal;

namespace ActualLab.Tests.Rpc;

/// <summary>
/// End-to-end coverage of the reconnect proof gate on the ASP.NET Core WebSocket and HTTP/2
/// endpoints. The OWIN endpoint shares the very same policy through
/// <see cref="RpcReconnectProof.TryVerify"/>, which <see cref="RpcReconnectProofTest"/> covers
/// directly - an OWIN host can't be started under this TFM.
/// </summary>
public class RpcReconnectProofGateTest(ITestOutputHelper @out) : TestBase(@out)
{
    private static readonly string Format = RpcTestBase.DefaultWireFormat;

    [Fact]
    public async Task UnknownClientIdConnectsWithoutProof()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);

        // act
        var status = await host.Connect(NewClientId());

        // assert
        status.Should().BeNull();
        host.PeerCount.Should().Be(1);
    }

    [Fact]
    public async Task UnknownClientIdConnectsWithGarbageProof()
    {
        // arrange
        // D8: this is exactly what a client that reached a different replica sends
        await using var host = await NewHost(requireReconnectProof: true);

        // act
        var status = await host.Connect(NewClientId(), "not-a-number", "!!!");

        // assert
        status.Should().BeNull();
        host.PeerCount.Should().Be(1);
    }

    [Fact]
    public async Task ServerIssuesASecretToTheConnectedPeer()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();

        // act
        await host.Connect(clientId);

        // assert
        var peer = host.GetServerPeer(clientId);
        peer.Should().NotBeNull();
        peer!.ReconnectSecret.Should().MatchRegex("^[A-Za-z0-9_-]{43}$");
        peer.LastSeenReconnectCounter.Should().Be(0);
    }

    [Fact]
    public async Task ValidProofConnectsAndAdvancesTheCounter()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        var peer = host.GetServerPeer(clientId)!;

        // act
        var status = await host.ConnectWithProof(clientId, peer.ReconnectSecret, 7);

        // assert
        status.Should().BeNull();
        peer.LastSeenReconnectCounter.Should().Be(7);
    }

    [Theory]
    [InlineData(7)] // Replay of the exact counter already used
    [InlineData(3)] // Older counter
    public async Task ReplayedCounterIsRejected(long counter)
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        var peer = host.GetServerPeer(clientId)!;
        (await host.ConnectWithProof(clientId, peer.ReconnectSecret, 7)).Should().BeNull();
        var peerCount = host.PeerCount;

        // act
        var status = await host.ConnectWithProof(clientId, peer.ReconnectSecret, counter);

        // assert
        status.Should().Be(HttpStatusCode.Forbidden);
        peer.LastSeenReconnectCounter.Should().Be(7);
        host.PeerCount.Should().Be(peerCount);
    }

    [Fact]
    public async Task ForgedProofIsRejected()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        host.MarkConnected(clientId);
        var peer = host.GetServerPeer(clientId)!;

        // act
        var status = await host.ConnectWithProof(clientId, RpcReconnectProof.NewSecret(), 7);

        // assert
        status.Should().Be(HttpStatusCode.Forbidden);
        peer.LastSeenReconnectCounter.Should().Be(0);
    }

    [Fact]
    public async Task TamperedProofIsRejected()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        host.MarkConnected(clientId);
        var peer = host.GetServerPeer(clientId)!;
        var proof = RpcReconnectProof.Compute(peer.ReconnectSecret, clientId, "7");
        var tamperedProof = (proof[0] == 'a' ? 'b' : 'a') + proof[1..];

        // act
        var status = await host.Connect(clientId, "7", tamperedProof);

        // assert
        status.Should().Be(HttpStatusCode.Forbidden);
        peer.LastSeenReconnectCounter.Should().Be(0);
    }

    [Theory]
    [InlineData("!!!")]
    [InlineData("tooShort")]
    public async Task UndecodableProofIsRejected(string proof)
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        host.MarkConnected(clientId);

        // act
        var status = await host.Connect(clientId, "7", proof);

        // assert
        status.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task HalfPresentProofPairIsRejected()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: false);
        var clientId = NewClientId();
        await host.Connect(clientId);
        host.MarkConnected(clientId);
        var peer = host.GetServerPeer(clientId)!;
        var proof = RpcReconnectProof.Compute(peer.ReconnectSecret, clientId, "7");

        // act + assert
        (await host.Connect(clientId, "7", null)).Should().Be(HttpStatusCode.Forbidden);
        (await host.Connect(clientId, null, proof)).Should().Be(HttpStatusCode.Forbidden);
        peer.LastSeenReconnectCounter.Should().Be(0);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1e3")]
    [InlineData(" 1")]
    [InlineData("1 ")]
    public async Task NonCanonicalCounterIsRejected(string counterText)
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        host.MarkConnected(clientId);
        var peer = host.GetServerPeer(clientId)!;
        var proof = RpcReconnectProof.Compute(peer.ReconnectSecret, clientId, counterText);

        // act
        var status = await host.Connect(clientId, counterText, proof);

        // assert
        status.Should().Be(HttpStatusCode.Forbidden);
        peer.LastSeenReconnectCounter.Should().Be(0);
    }

    [Fact]
    public async Task LegacyClientConnectsWhenProofIsNotRequired()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: false);
        var clientId = NewClientId();
        await host.Connect(clientId);

        // act
        var status = await host.Connect(clientId);

        // assert
        status.Should().BeNull();
    }

    [Fact]
    public async Task ClientWithoutHandshakeReconnectsWithoutProof()
    {
        // arrange
        // It never got the secret. RpcReconnectProofClientTest covers the clients that did.
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);

        // act
        var status = await host.Connect(clientId);

        // assert
        status.Should().BeNull();
    }

    [Fact]
    public async Task ProvenClientCantDowngradeToNoProof()
    {
        // arrange
        // Without this, RequireReconnectProof: false protects nothing - an attacker just omits
        // c and p and is treated as a legacy client, which is exactly the eviction the gate exists
        // to stop.
        await using var host = await NewHost(requireReconnectProof: false);
        var clientId = NewClientId();
        await host.Connect(clientId);
        var secret = host.GetServerPeer(clientId)!.ReconnectSecret;
        (await host.ConnectWithProof(clientId, secret, 1)).Should().BeNull();

        // act
        var status = await host.Connect(clientId);

        // assert
        status.Should().Be(HttpStatusCode.Forbidden);
        host.GetServerPeer(clientId)!.LastSeenReconnectCounter.Should().Be(1); // Rejection burns no counter space
    }

    [Fact]
    public async Task ProvenClientKeepsConnectingWithProof()
    {
        // arrange
        // The latch must not lock out the client it is protecting.
        await using var host = await NewHost(requireReconnectProof: false);
        var clientId = NewClientId();
        await host.Connect(clientId);
        var secret = host.GetServerPeer(clientId)!.ReconnectSecret;

        // act + assert
        (await host.ConnectWithProof(clientId, secret, 1)).Should().BeNull();
        (await host.ConnectWithProof(clientId, secret, 2)).Should().BeNull();
        (await host.ConnectWithProof(clientId, secret, 3)).Should().BeNull();

        host.GetServerPeer(clientId)!.LastSeenReconnectCounter.Should().Be(3);
    }

    [Fact]
    public async Task RejectedRequestsCreateNoPeerAndBurnNoCounterSpace()
    {
        // Half of the eviction-DoS regression test: a request that fails the gate must not reach
        // GetServerPeer at all. RpcReconnectProofClientTest covers the other half - that a
        // genuinely connected incumbent survives the same barrage.
        await using var host = await NewHost(requireReconnectProof: true);
        var clientId = NewClientId();
        await host.Connect(clientId);
        host.MarkConnected(clientId);
        var peer = host.GetServerPeer(clientId)!;
        var peerCount = host.PeerCount;

        for (var i = 0; i < 50; i++) {
            var status = await host.ConnectWithProof(clientId, RpcReconnectProof.NewSecret(), i + 1);
            status.Should().Be(HttpStatusCode.Forbidden);
        }

        host.PeerCount.Should().Be(peerCount);
        host.GetServerPeer(clientId).Should().BeSameAs(peer);
        peer.LastSeenReconnectCounter.Should().Be(0);
    }

    [Fact]
    public async Task HttpEndpointGateBehavesTheSameWay()
    {
        // arrange
        await using var host = await NewHost(requireReconnectProof: true, useHttp: true);
        var clientId = NewClientId();
        (await host.HttpConnect(clientId)).Should().Be(HttpStatusCode.OK);
        var peer = host.GetServerPeer(clientId)!;

        // act + assert: a valid proof
        var proof = RpcReconnectProof.Compute(peer.ReconnectSecret, clientId, "5");
        (await host.HttpConnect(clientId, "5", proof)).Should().Be(HttpStatusCode.OK);
        peer.LastSeenReconnectCounter.Should().Be(5);

        // act + assert: a replay, no proof, a wrong counter
        (await host.HttpConnect(clientId, "5", proof)).Should().Be(HttpStatusCode.Forbidden); // Replay
        (await host.HttpConnect(clientId)).Should().Be(HttpStatusCode.Forbidden); // No proof
        (await host.HttpConnect(clientId, "6", proof)).Should().Be(HttpStatusCode.Forbidden); // Wrong counter
        peer.LastSeenReconnectCounter.Should().Be(5);
    }

    // Private methods

    private static string NewClientId()
        => Guid.NewGuid().ToString("N");

    private async Task<TestHost> NewHost(bool requireReconnectProof, bool useHttp = false)
    {
        var baseServices = new ServiceCollection();
        baseServices.AddLogging(logging => logging.ClearProviders());
        baseServices.AddRpc();
        baseServices.AddSingleton(_ => RpcPeerOptions.Default with {
            PeerFactory = (hub, route) => route.Ref.IsServer
                ? new RpcReconnectProofTest.TestServerPeer(hub, route)
                : new RpcClientPeer(hub, route),
        });
        // useHttpClient makes Kestrel listen with HttpProtocols.Http2, which the HTTP/2 endpoint
        // requires and the WebSocket one can't use - so a host serves one or the other, not both.
        var webHost = new RpcWebHost(baseServices, GetType().Assembly, useHttp) {
            RequireReconnectProof = requireReconnectProof,
        };
        var serving = await webHost.Serve();
        return new TestHost(webHost, serving, Out);
    }

    // Nested types

    private sealed class TestHost(RpcWebHost webHost, IAsyncDisposable serving, ITestOutputHelper @out)
        : IAsyncDisposable
    {
        public int PeerCount => webHost.Services.RpcHub().InternalServices.Peers.Count;

        public async ValueTask DisposeAsync()
        {
            await serving.DisposeAsync();
            webHost.Dispose();
        }

        public RpcServerPeer? GetServerPeer(string clientId)
        {
            var rpcRef = RpcRef.NewServer(clientId, Format);
            return webHost.Services.RpcHub().TryGetServerPeer(rpcRef, out var peer) ? peer : null;
        }

        // The raw sockets used here never complete a handshake
        public void MarkConnected(string clientId)
            => ((RpcReconnectProofTest.TestServerPeer)GetServerPeer(clientId)!).ApplyHandshake();

        public Task<HttpStatusCode?> ConnectWithProof(string clientId, string secret, long counter)
        {
            var counterText = counter.ToString(CultureInfo.InvariantCulture);
            return Connect(clientId, counterText, RpcReconnectProof.Compute(secret, clientId, counterText));
        }

        public async Task<HttpStatusCode?> Connect(string clientId, string? counterText = null, string? proof = null)
        {
            var uri = new Uri($"ws://{webHost.ServerUri.Authority}/rpc/ws{BuildQuery(clientId, counterText, proof)}");
            using var client = new ClientWebSocket();
#if NET7_0_OR_GREATER
            client.Options.CollectHttpResponseDetails = true;
#endif
            try {
                await client.ConnectAsync(uri, CancellationToken.None);
                return null;
            }
            catch (WebSocketException e) {
                @out.WriteLine(e.Message);
#if NET7_0_OR_GREATER
                return client.HttpStatusCode;
#else
                return e.Message.Contains("'403'") ? HttpStatusCode.Forbidden : HttpStatusCode.BadRequest;
#endif
            }
        }

        public async Task<HttpStatusCode> HttpConnect(string clientId, string? counterText = null, string? proof = null)
        {
            // The endpoint holds the response open for the connection's lifetime, so
            // ResponseHeadersRead plus an immediate dispose is what "did the gate pass?" looks like.
            var uri = new Uri($"{webHost.ServerUri}rpc/http{BuildQuery(clientId, counterText, proof)}");
            using var httpClient = new HttpClient(new SocketsHttpHandler());
            using var request = new HttpRequestMessage(HttpMethod.Post, uri) {
                Version = HttpVersion.Version20,
#if NET5_0_OR_GREATER
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
#endif
                Content = new StreamContent(new MemoryStream()) {
                    Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") },
                },
            };
            using var response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead)
                .ConfigureAwait(false);
            return response.StatusCode;
        }

        private static string BuildQuery(string clientId, string? counterText, string? proof)
        {
            var query = $"?clientId={clientId}&f={Format}";
            if (counterText is not null)
                query += $"&c={Uri.EscapeDataString(counterText)}";
            if (proof is not null)
                query += $"&p={Uri.EscapeDataString(proof)}";
            return query;
        }
    }
}
#endif
