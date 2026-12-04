using ActualLab.Fusion.EntityFramework;
using ActualLab.Fusion.Extensions;

namespace ActualLab.Fusion.Tests.Extensions;

public class NestedCommandInvalidationTest : FusionTestBase
{
    public NestedCommandInvalidationTest(ITestOutputHelper @out) : base(@out)
        => UseTestClock = true;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        fusion.AddService<NestedCommandInvalidationTester>();
    }

    [Fact]
    public async Task BasicTest()
    {
        // arrange
        var kvs = Services.GetRequiredService<IKeyValueStore>();
        var shard = DbShard.Single;

        // act + assert: capture
        var c1 = await Computed.Capture(() => kvs.Get(shard, "1"));
        var c2 = await Computed.Capture(() => kvs.Get(shard, "2"));
        var c3 = await Computed.Capture(() => kvs.Get(shard, "3"));
        c1.Value.Should().BeNull();
        c2.Value.Should().BeNull();
        c3.Value.Should().BeNull();

        // act
        var commander = Services.Commander();
        var command = new NestedCommandInvalidationTester_SetMany(["1", "2", "3"], "v");
        await commander.Call(command);

        // assert
        c1.IsInvalidated().Should().BeTrue();
        c2.IsInvalidated().Should().BeTrue();
        c3.IsInvalidated().Should().BeTrue();
        c1 = await c1.Update();
        c2 = await c2.Update();
        c3 = await c3.Update();
        c1.Value.Should().Be("v3");
        c2.Value.Should().Be("v2");
        c3.Value.Should().Be("v1");
    }
}
