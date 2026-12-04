using ActualLab.Resilience;

namespace ActualLab.Tests.Resilience;

public class ExceptionExtTest
{
    [Fact]
    public void IsServiceProviderDisposedExceptionShouldDetectDisposedProvider()
    {
        // arrange
        var services = new ServiceCollection().AddSingleton<object>().BuildServiceProvider();
        services.Dispose();
        var realError = Record.Exception(() => services.GetRequiredService<object>());

        // act
        var isRealErrorDetected = realError.IsServiceProviderDisposedException();
        var isByNameDetected = new ObjectDisposedException("IServiceProvider").IsServiceProviderDisposedException();
        var isWrappedDetected = new AggregateException(new InvalidOperationException(
            "Outer", new ObjectDisposedException("IServiceProvider"))).IsServiceProviderDisposedException();
        var isJsDisconnectedDetected = new JSDisconnectedException().IsServiceProviderDisposedException();

        // assert
        realError.Should().BeOfType<ObjectDisposedException>();
        isRealErrorDetected.Should().BeTrue();
        isByNameDetected.Should().BeTrue();
        isWrappedDetected.Should().BeTrue();
        isJsDisconnectedDetected.Should().BeTrue();
    }

    [Fact]
    public void IsServiceProviderDisposedExceptionShouldIgnoreOtherErrors()
    {
        // act
        var results = new[] {
            ((Exception?)null).IsServiceProviderDisposedException(),
            new ObjectDisposedException("SomethingElse").IsServiceProviderDisposedException(),
            new InvalidOperationException("IServiceProvider").IsServiceProviderDisposedException(),
        };

        // assert
        results.Should().AllBeEquivalentTo(false);
    }

    // Nested types

    // Detection is by type name only, so a local type with Blazor's name stands in for the real one
#pragma warning disable RCS1194
    private sealed class JSDisconnectedException : Exception;
#pragma warning restore RCS1194
}
