using ActualLab.Interception;
using ActualLab.Rpc;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

// Released apps use these formats, so their bytes must never change
public class RpcOldByteFormatTest(ITestOutputHelper @out) : TestBase(@out)
{
    [Theory]
    [InlineData("msgpack5",
        "03030D247379732E41636B456E643A31A680808000D92436663936313966662D386238362D643031312D623432642D30"
        + "306330346663393634666602683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0B8D0B501230C4141414141414141"
        + "4141414103AC020D247379732E41636B456E643A310301020302683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0"
        + "B8D0B501230C41414141414141414141414100050D247379732E41636B456E643A310104")]
    [InlineData("msgpack5c",
        "030338D4429AA680808000D92436663936313966662D386238362D643031312D623432642D3030633034666339363466"
        + "6602683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0B8D0B501230C41414141414141414141414103AC0238D442"
        + "9A0301020302683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0B8D0B501230C4141414141414141414141410005"
        + "38D4429A0104")]
    [InlineData("msgpack6",
        "03030D247379732E41636B456E643A3126000000D92436663936313966662D386238362D643031312D623432642D3030"
        + "6330346663393634666602683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0B8D0B501230C414141414141414141"
        + "41414103AC020D247379732E41636B456E643A310300000001020302683102763102683210D0B7D0BDD0B0D187D0B5D0"
        + "BDD0B8D0B501230C41414141414141414141414100050D247379732E41636B456E643A310100000004")]
    [InlineData("msgpack6c",
        "030338D4429A26000000D92436663936313966662D386238362D643031312D623432642D303063303466633936346666"
        + "02683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0B8D0B501230C41414141414141414141414103AC0238D4429A"
        + "0300000001020302683102763102683210D0B7D0BDD0B0D187D0B5D0BDD0B8D0B501230C414141414141414141414141"
        + "000538D4429A0100000004")]
    public void WireBytesShouldNotChange(string formatKey, string expectedHex)
    {
        // arrange
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddRpc().AddTestFormats();
        using var serviceProvider = services.BuildServiceProvider();
        var hub = serviceProvider.RpcHub();
        var peer = new RpcClientPeer(hub, RpcRef.NewClient("old-format-test", formatKey).Route);
        var serializer = peer.MessageSerializer;
        var method = hub.ServiceRegistry[typeof(IRpcSystemCalls)]["AckEnd:1"];
        RpcHeader[] headers = [
            new("h1", "v1"), new("h2", "значение"), new(WellKnownRpcHeaders.Hash, new byte[9]),
        ];
        var context = new RpcOutboundContext(peer) {
            Arguments = ArgumentList.New(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff")),
            MethodDef = method,
        };
        var messages = new[] {
            new RpcOutboundMessage(context, method, 3, false, headers), // The arguments are serialized in place
            new RpcOutboundMessage(context, method, 300, false, headers, new byte[] { 1, 2, 3 }),
            new RpcOutboundMessage(context, method, 5, false, null, new byte[] { 4 }),
        };
        using var buffer = new ArrayPoolBuffer<byte>(256, mustClear: false);

        // act
        foreach (var message in messages)
            serializer.WriteFunc.Invoke(buffer, message, null);
        var actualHex = BitConverter.ToString(buffer.WrittenSpan.ToArray()).Replace("-", "");
        Out.WriteLine($"{formatKey}: {actualHex}");

        // assert
        actualHex.Should().Be(expectedHex);
        var offset = 0;
        foreach (var message in messages) {
            var read = serializer.ReadFunc.Invoke(buffer.WrittenMemory[offset..], null, out var readLength);
            offset += readLength;
            read.RelatedId.Should().Be(message.RelatedId);
            read.MethodRef.HashCode.Should().Be(method.Ref.HashCode);
            read.Headers.OrEmpty().Select(h => (h.Name, h.AsText()))
                .Should().Equal(message.Headers.OrEmpty().Select(h => (h.Name, h.AsText())));
            if (message.HasArgumentData)
                read.ArgumentData.ToArray().Should().Equal(message.ArgumentData.ToArray());
        }
        offset.Should().Be(buffer.WrittenCount);
    }
}
