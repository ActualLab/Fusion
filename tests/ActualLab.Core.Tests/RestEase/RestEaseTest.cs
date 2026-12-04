using ActualLab.RestEase;

namespace ActualLab.Tests.RestEase;

// Checks different request patterns with RestEase
public class RestEaseTest(ITestOutputHelper @out) : RpcTestBase(@out)
{
    protected override void ConfigureServices(IServiceCollection services, bool isClient)
    {
        base.ConfigureServices(services, isClient);
        if (isClient) {
            var restEase = services.AddRestEase();
            restEase.AddClient<IRestEaseClient>();
        }
    }

    [Fact]
    public async Task GetFromQueryImplicit()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act + assert
        (await service.GetFromQueryImplicit("abcD")).Should().Be("abcD");
    }

    [Fact]
    public async Task GetFromQuery()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act + assert
        (await service.GetFromQuery("abcD")).Should().Be("abcD");
    }

    [Fact]
    public async Task GetJsonString()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act + assert
        (await service.GetJsonString("abcD")).Value.Should().Be("abcD");
    }

    [Fact]
    public async Task GetFromPath()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act + assert
        (await service.GetFromPath("abcD")).Should().Be("abcD");
    }

    [Fact]
    public async Task PostFromQueryImplicit()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act
        var jsonString = await service.PostFromQueryImplicit("abcD");

        // assert
        jsonString.Value.Should().Be("abcD");
    }

    [Fact]
    public async Task PostFromQuery()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act
        var jsonString = await service.PostFromQuery("abcD");

        // assert
        jsonString.Value.Should().Be("abcD");
    }

#if NETCOREAPP
    [Fact]
    public async Task GetFromQueryComplex()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        var model = new QueryParamModel { Name = "alex", Description = "mercer" };

        // act
        var result = await service.GetFromQueryComplex(model);

        // assert
        result.Name.Should().Be(model.Name);
        result.Description.Should().Be(model.Description);
    }
#endif

    [Fact]
    public async Task PostFromPath()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act
        var jsonString = await service.PostFromPath("abcD");

        // assert
        jsonString.Value.Should().Be("abcD");
    }

    [Fact]
    public async Task PostWithBody()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act
        var jsonString = await service.PostWithBody(new StringWrapper("abcD"));

        // assert
        jsonString.Value.Should().Be("abcD");
    }

    [Fact]
    public async Task ConcatQueryAndPath()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act
        var jsonString = await service.ConcatQueryAndPath("ab", "cD");

        // assert
        jsonString.Value.Should().Be("abcD");
    }

    [Fact]
    public async Task ConcatPathAndBody()
    {
        // arrange
        await ResetClientServices();
        await using var serving = await WebHost.Serve();
        var service = ClientServices.GetRequiredService<IRestEaseClient>();

        // act
        var jsonString = await service.ConcatPathAndBody("ab", "cD");

        // assert
        jsonString.Value.Should().Be("abcD");
    }
}
