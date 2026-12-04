using ActualLab.Fusion.Testing;
using ActualLab.Fusion.Tests.Services;
using ActualLab.Fusion.Tests.UIModels;

namespace ActualLab.Fusion.Tests;

public class KeyValueModelTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        if (!isClient)
            fusion.AddService<IKeyValueService<string>, KeyValueService<string>>();
        else
            fusion.AddClient<IKeyValueService<string>>();
        services.AddSingleton<ComputedState<KeyValueModel<string>>, StringKeyValueModelState>();
    }

    [Fact]
    public async Task BasicTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();

        // act + assert: the server-side service
        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        (await kv.TryGet("")).Should().Be(Option.None<string>());
        (await kv.Get("")).Should().BeNull();
        await kv.Set("", "1");
        (await kv.TryGet("")).Should().Be(Option.Some("1"));
        (await kv.Get("")).Should().Be("1");

        // act + assert: the first read
        using var kvm = ClientServices.GetRequiredService<ComputedState<KeyValueModel<string>>>();
        var kvc = ClientServices.GetRequiredService<IKeyValueService<string>>();

        // First read
        var c = kvm.Computed;
        c.IsConsistent().Should().BeFalse();
        c.Value.Should().Be(null);

        await ComputedTest.When(async ct => {
            await kvm.Computed.UseUntyped(ct);
            var snapshot = kvm.Snapshot;
            var c = (Computed<KeyValueModel<string>>)snapshot.Computed;
            c.IsConsistent().Should().BeTrue();
            c.Value.Key.Should().Be("");
            c.Value.Value.Should().Be("1");
            c.Value.UpdateCount.Should().Be(1);
        }, TimeSpan.FromSeconds(2));

        // act + assert: update
        await kvc.Set(kvm.Computed.Value.Key, "2");
        var s = kvm.Snapshot;
        c = kvm.Computed;
        c.Value.Value.Should().Be("1");
        c.Value.UpdateCount.Should().Be(1);

        await c.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(0.3)); // Invalidations are instant
        await s.WhenUpdated().WaitAsync(TimeSpan.FromSeconds(0.8)); // Update delay is 0.5s
        c = kvm.Computed;
        c.IsConsistent().Should().BeTrue();
        c.Value.Value.Should().Be("2");
        c.Value.UpdateCount.Should().Be(2);
    }

    [Fact]
    public async Task CommandTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();

        // act + assert: server commands
        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();
        var commander = WebServices.Commander();
        (await kv.Get("")).Should().BeNull();

        await commander.Call(new KeyValueService_Set<string>("", "1"));
        (await kv.Get("")).Should().Be("1");

        await commander.Call(new KeyValueService_Set<string>("", "2"));
        (await kv.Get("")).Should().Be("2");

        // act + assert: client commands
        var clientCommander = ClientServices.Commander();
        var kvc = ClientServices.GetRequiredService<IKeyValueService<string>>();
        (await kv.Get("")).Should().Be("2");

        await clientCommander.Call(new KeyValueService_Set<string>("", "1"));
        await Task.Delay(100); // Remote invalidation takes some time
        (await kvc.Get("")).Should().Be("1");

        await clientCommander.Call(new KeyValueService_Set<string>("", "2"));
#if NETCOREAPP
        await Task.Delay(100); // Remote invalidation takes some time
#else
        await Task.Delay(250); // Remote invalidation takes some time
#endif
        (await kvc.Get("")).Should().Be("2");
    }

    [Fact]
    public async Task ExceptionTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var kv = WebServices.GetRequiredService<IKeyValueService<string>>();

        // act + assert: the server-side service
        try {
            await kv.Get("error");
        }
        catch (ArgumentException ae) {
            ae.Message.Should().StartWith("Error!");
        }

        // act + assert: the client
        var kvc = ClientServices.GetRequiredService<IKeyValueService<string>>();
        try {
            await kvc.Get("error");
        }
        catch (ArgumentException ae) {
            ae.Message.Should().StartWith("Error!");
        }
    }

    [Fact]
    public async Task ClientExceptionTest()
    {
        // arrange
        await ResetClientServices();
        await using var _ = await WebHost.Serve();
        var kv = ClientServices.GetRequiredService<IKeyValueService<string>>();

        // act + assert: the client
        try {
            await kv.Get("error");
        }
        catch (ArgumentException ae) {
            ae.Message.Should().StartWith("Error!");
        }

        // act + assert: the same client
        var kvc = ClientServices.GetRequiredService<IKeyValueService<string>>();
        try {
            await kvc.Get("error");
        }
        catch (ArgumentException ae) {
            ae.Message.Should().StartWith("Error!");
        }
    }
}
