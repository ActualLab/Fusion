using ActualLab.Fusion.Client;
using ActualLab.Fusion.Tests.Services;

namespace ActualLab.Fusion.Tests;

public class EdgeCaseServiceTest(ITestOutputHelper @out) : FusionTestBase(@out)
{
    protected override FusionTestFeatures Features => FusionTestFeatures.None;

    protected override void ConfigureTestServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureTestServices(services, isClient);
        var fusion = services.AddFusion();
        if (!isClient)
            fusion.AddService<IEdgeCaseService, EdgeCaseService>();
        else
            fusion.AddClient<IEdgeCaseService>();
    }

    [Fact(Timeout = 30_000)]
    public async Task TestService()
    {
        // arrange
        // await using var serving = await WebSocketHost.Serve();
        var service = Services.GetRequiredService<IEdgeCaseService>();

        // act + assert
        await ActualTest(service);
    }

    [Fact(Timeout = 30_000)]
    public async Task TestClient()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var client = ClientServices.GetRequiredService<IEdgeCaseService>();
        // await client.SetSuffix("");

        // act + assert
        await ActualTest(client);
    }

    [Fact(Timeout = 30_000)]
    public async Task TestNullable()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var client = ClientServices.GetRequiredService<IEdgeCaseService>();
        var actualService = WebServices.GetRequiredService<IEdgeCaseService>();

        // act + assert: a non-null value
        (await client.GetNullable(1)).Should().Be((long?)1);
        using (Invalidation.Begin())
            _ = actualService.GetNullable(1);
        await Delay(0.2);
        (await client.GetNullable(1)).Should().Be((long?)1);

        // act + assert: a null value
        var c = await Computed.Capture(() => client.GetNullable(0));
        c.Value.Should().Be(null);
        using (Invalidation.Begin())
            _ = actualService.GetNullable(0);
        await Delay(0.2);
        c.IsConsistent().Should().BeFalse();
        using var cts = new CancellationTokenSource(1000);
        var c1 = await c.UpdateUntyped(cts.Token);
        c1.Version.Should().NotBe(c.Version);
        c1.Value.Should().Be(null);
    }

    private async Task ActualTest(IEdgeCaseService service)
    {
        var error = (Exception?)null;
        await service.SetSuffix("");
        (await service.GetSuffix()).Should().Be("");

        // ThrowIfContainsError method test
        var c1 = await Computed.Capture(() => service.ThrowIfContainsError("a"));
        c1.Value.Should().Be("a");

        var c2 = await Computed.Capture(() => service.ThrowIfContainsError("error"));
        c2.Error.Should().BeAssignableTo<ArgumentException>();
        c2.Error!.Message.Should().StartWith("Error!");

        var c3 = await Computed.Capture(() => service.ThrowIfContainsError(null!));
        if (c3 is IRemoteComputed) { // RPC arg. validator works, but only when there is an RPC :)
            c3.Error.Should().BeAssignableTo<ArgumentNullException>();
            await c3.WhenInvalidated().WaitAsync(TimeSpan.FromSeconds(2));
        }

        await service.SetSuffix("z");
        c1 = await Update(c1);
        c1.Value.Should().Be("az");

        c2 = await Update(c2);
        c2.Error.Should().BeAssignableTo<ArgumentException>();
        c2.Error!.Message.Should().StartWith("Error!");
        await service.SetSuffix("");

        // ThrowIfContainsErrorNonCompute method test
        (await service.ThrowIfContainsErrorNonCompute("a")).Should().Be("a");
        try {
            await service.ThrowIfContainsErrorNonCompute("error");
        } catch (Exception e) { error = e; }
        c2.Error.Should().BeAssignableTo<ArgumentException>();
        c2.Error!.Message.Should().StartWith("Error!");

        await service.SetSuffix("z");
        (await service.ThrowIfContainsErrorNonCompute("a")).Should().Be("az");
        try {
            await service.ThrowIfContainsErrorNonCompute("error");
        } catch (Exception e) { error = e; }
        c2.Error.Should().BeAssignableTo<ArgumentException>();
        c2.Error!.Message.Should().StartWith("Error!");
        await service.SetSuffix("");
    }

    private async Task<Computed<T>> Update<T>(Computed<T> computed, CancellationToken cancellationToken = default)
    {
        if (computed is IRemoteComputed)
            computed.Invalidate();
        return await computed.Update(cancellationToken);
    }
}
