using System.Diagnostics;
using ActualLab.Rpc.Diagnostics;
using ActualLab.Rpc.Infrastructure;

namespace ActualLab.Tests.Rpc;

public class RpcActivityInjectorTest(ITestOutputHelper @out) : TestBase(@out)
{
    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    public void CompliantTraceContextIsAdopted()
    {
        // arrange
        var traceState = NewTraceState(RpcActivityInjector.MaxTraceStateLength);
        var headers = NewHeaders(TraceParent, traceState);

        // act + assert
        RpcActivityInjector.TryExtract(headers, out var activityContext).Should().BeTrue();

        // assert
        activityContext.TraceState.Should().Be(traceState);
    }

    [Fact]
    public void OverLimitTraceStateIsDropped()
    {
        // arrange
        var headers = NewHeaders(TraceParent, NewTraceState(RpcActivityInjector.MaxTraceStateLength + 1));

        // act + assert
        RpcActivityInjector.TryExtract(headers, out var activityContext).Should().BeTrue();

        // assert
        activityContext.TraceState.Should().BeNull();
        activityContext.TraceId.Should().Be(ActivityTraceId.CreateFromString(TraceParent.AsSpan(3, 32)));
    }

    [Fact]
    public void OverLimitTraceParentIsRejected()
    {
        // arrange
        var headers = NewHeaders(TraceParent + "-extra", null);

        // act + assert
        RpcActivityInjector.TryExtract(headers, out var activityContext).Should().BeFalse();

        // assert
        activityContext.Should().Be(default(ActivityContext));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(RpcActivityInjector.MaxTraceStateLength + 1)]
    public void EmptyOrOverLimitTraceStateShouldNotBeInjected(int traceStateLength)
    {
        // arrange
        var context = NewContext(NewTraceState(traceStateLength));
        // The old trace state belongs to another trace parent
        var oldHeaders = NewHeaders(TraceParent, "old=1").With(new RpcHeader("h", "1"));

        // act
        var headers = RpcActivityInjector.Inject(null, context);
        var replacedHeaders = RpcActivityInjector.Inject(oldHeaders, context);

        // assert
        headers.Select(x => x.Key).Should().Equal(WellKnownRpcHeaders.W3CTraceParent);
        replacedHeaders.Select(x => x.Key).Should().BeEquivalentTo(
            [WellKnownRpcHeaders.W3CTraceParent, new RpcHeader("h", "").Key]);
    }

    [Fact]
    public void TraceStateAtLimitShouldBeInjected()
    {
        // arrange
        var traceState = NewTraceState(RpcActivityInjector.MaxTraceStateLength);

        // act
        var headers = RpcActivityInjector.Inject(null, NewContext(traceState));

        // assert
        headers.TryGet(WellKnownRpcHeaders.W3CTraceState).Should().Be(traceState);
    }

    // Private methods

    private static ActivityContext NewContext(string traceState)
        => new(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded, traceState);

    private static RpcHeader[] NewHeaders(string traceParent, string? traceState)
    {
        var headers = new List<RpcHeader> { new(WellKnownRpcHeaders.W3CTraceParent, traceParent) };
        if (traceState is not null)
            headers.Add(new RpcHeader(WellKnownRpcHeaders.W3CTraceState, traceState));

        return headers.ToArray();
    }

    private static string NewTraceState(int length)
        => string.Concat(Enumerable.Repeat("k=v,", 1 + (length / 4)))[..length];
}
