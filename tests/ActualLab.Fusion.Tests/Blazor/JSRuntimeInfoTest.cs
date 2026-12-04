using ActualLab.Fusion.Blazor;
using Microsoft.JSInterop;

namespace ActualLab.Fusion.Tests.Blazor;

public class JSRuntimeInfoTest
{
    [Fact]
    public void NullRuntimeShouldBeNonInteractive()
    {
        // act
        var info = new JSRuntimeInfo(null);

        // assert
        info.Runtime.Should().BeNull();
        info.IsRemote.Should().BeFalse();
        info.IsPrerendering.Should().BeFalse();
        info.IsInteractive.Should().BeFalse();
        info.ToString().Should().Contain("IsInteractive: False");
    }

    [Fact]
    public void LocalRuntimeShouldBeInteractive()
    {
        // arrange
        var runtime = new TestJSRuntime();

        // act
        var info = new JSRuntimeInfo(runtime);

        // assert
        info.Runtime.Should().BeSameAs(runtime);
        info.IsRemote.Should().BeFalse();
        info.IsInteractive.Should().BeTrue();
    }

    [Fact]
    public void UnsupportedRuntimeShouldBeTreatedAsMissing()
    {
        // act
        var info = new JSRuntimeInfo(new UnsupportedJavaScriptRuntime());

        // assert
        info.Runtime.Should().BeNull();
        info.IsInteractive.Should().BeFalse();
    }

    [Fact]
    public void RemoteRuntimeShouldBePrerenderingUntilClientProxyIsSet()
    {
        // arrange
        var prerenderingRuntime = new RemoteJSRuntime();
        var connectedRuntime = new RemoteJSRuntime { ClientProxy = "proxy" };

        // act
        var prerenderingInfo = new JSRuntimeInfo(prerenderingRuntime);
        var connectedInfo = new JSRuntimeInfo(connectedRuntime);

        // assert
        prerenderingInfo.IsRemote.Should().BeTrue();
        prerenderingInfo.IsPrerendering.Should().BeTrue();
        prerenderingInfo.IsInteractive.Should().BeFalse();
        connectedInfo.IsRemote.Should().BeTrue();
        connectedInfo.ClientProxy.Should().Be("proxy");
        connectedInfo.IsPrerendering.Should().BeFalse();
        connectedInfo.IsInteractive.Should().BeTrue();
    }

    // Nested types

    private class TestJSRuntime : IJSRuntime
    {
        private const DynamicallyAccessedMemberTypes JsonSerialized =
            DynamicallyAccessedMemberTypes.PublicConstructors
            | DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicProperties;

        public ValueTask<TValue> InvokeAsync<[DynamicallyAccessedMembers(JsonSerialized)] TValue>(
            string identifier, object?[]? args)
            => throw new NotSupportedException();

        public ValueTask<TValue> InvokeAsync<[DynamicallyAccessedMembers(JsonSerialized)] TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args)
            => throw new NotSupportedException();
    }

    // JSRuntimeInfo recognizes Blazor's runtimes by type name
    private sealed class UnsupportedJavaScriptRuntime : TestJSRuntime;

    private sealed class RemoteJSRuntime : TestJSRuntime
    {
#pragma warning disable IDE0052, CS0414
        private object? _clientProxy;
#pragma warning restore IDE0052, CS0414

        public object? ClientProxy {
            set => _clientProxy = value;
        }
    }
}
