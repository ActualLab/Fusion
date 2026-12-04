using ActualLab.Rpc;
using ActualLab.Testing.Logging;

namespace ActualLab.Fusion.Tests;

public class ConsolidationErrorLogTest(ITestOutputHelper @out) : SimpleFusionTestBase(@out)
{
    [Fact]
    public async Task RerouteDuringConsolidationShouldNotBeLoggedAsError()
    {
        // arrange
        var logs = new CapturingLoggerProvider();
        var services = CreateServices(s => {
            s.AddLogging(x => x.AddProvider(logs));
            s.AddFusion().AddService<RerouteOnUpdateService>();
        });
        var svc = services.GetRequiredService<RerouteOnUpdateService>();
        var c0 = (ConsolidatingComputed<int>)await Computed.Capture(() => svc.Get());

        // act
        svc.MustReroute = true;
        svc.Source.Set(1);
        await (c0.WhenConsolidated ?? Task.CompletedTask);

        // assert
        c0.IsConsistent().Should().BeFalse();
        var lines = logs.Content.Split('\n').Where(x => x.Contains("Consolidation failed")).ToList();
        lines.Should().NotBeEmpty();
        lines.Should().NotContain(x => x.StartsWith("E "));
    }

    // Nested types

    public class RerouteOnUpdateService(StateFactory stateFactory) : IComputeService
    {
        public MutableState<int> Source { get; } = stateFactory.NewMutable<int>();
        public bool MustReroute { get; set; }

        [ComputeMethod(ConsolidationDelay = 0)]
        public virtual async Task<int> Get(CancellationToken cancellationToken = default)
        {
            var value = await Source.Use(cancellationToken);
            return MustReroute ? throw RpcRerouteException.MustReroute() : value;
        }
    }
}
