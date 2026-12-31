using System.Net;
using System.Net.Http;
using ActualLab.RestEase;
using RestEase;

namespace ActualLab.Tests.RestEase;

public class RestEaseBuilderTest
{
    private const string OwnClientName = "own";

    [Fact]
    public async Task OnlyRestEaseClientsShouldThrowOnServerErrors()
    {
        // arrange
        await using var services = NewServices(_ => { });

        // act + assert
        await Assert.ThrowsAsync<RemoteException>(() => services.GetRequiredService<ITestClient>().Get());
        (await GetStatusCode(services, OwnClientName)).Should().Be(HttpStatusCode.InternalServerError);
        (await GetStatusCode(services, "unrelated")).Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task AddHttpMessageHandlerShouldAffectSpecifiedClient()
    {
        // arrange
        await using var services = NewServices(x => x.AddHttpMessageHandler(OwnClientName));

        // act + assert
        await Assert.ThrowsAsync<RemoteException>(() => GetStatusCode(services, OwnClientName));
        (await GetStatusCode(services, "unrelated")).Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task AddHttpMessageHandlerToAllClientsShouldAffectEveryClient()
    {
        // arrange
        await using var services = NewServices(x => x.AddHttpMessageHandlerToAllClients());

        // act + assert
        await Assert.ThrowsAsync<RemoteException>(() => services.GetRequiredService<ITestClient>().Get());
        await Assert.ThrowsAsync<RemoteException>(() => GetStatusCode(services, OwnClientName));
        await Assert.ThrowsAsync<RemoteException>(() => GetStatusCode(services, "unrelated"));
    }

    [Fact]
    public async Task IgnoredClientRegistrationShouldNotAddHandler()
    {
        // arrange
        await using var services = NewServices(x => x.AddClient<ITestClient>(OwnClientName));

        // act + assert
        await Assert.ThrowsAsync<RemoteException>(() => services.GetRequiredService<ITestClient>().Get());
        (await GetStatusCode(services, OwnClientName)).Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task HandlerShouldWrapHandlersAddedLater()
    {
        // arrange
        var handler = new StatusCodeRecorder();
        await using var services = NewServices(x => x.ConfigureHttpClient((_, _, options) =>
            options.HttpMessageHandlerBuilderActions.Add(b => b.AdditionalHandlers.Insert(0, handler))));

        // act + assert
        await Assert.ThrowsAsync<RemoteException>(() => services.GetRequiredService<ITestClient>().Get());
        handler.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public async Task ConfigureHttpClientShouldAccumulate()
    {
        // arrange
        var calls = new List<string>();
        await using var services = NewServices(x => x
            .ConfigureHttpClient((_, name, _) => calls.Add($"1:{name}"))
            .ConfigureHttpClient((_, name, _) => calls.Add($"2:{name}")));

        // act
        await GetStatusCode(services, OwnClientName);

        // assert
        calls.Should().Equal($"1:{OwnClientName}", $"2:{OwnClientName}");
    }

    // Private methods

    private static ServiceProvider NewServices(Action<RestEaseBuilder> configure)
    {
        var services = new ServiceCollection();
        var restEase = services.AddRestEase();
        restEase.AddClient<ITestClient>();
        restEase.ConfigureHttpClient((_, _, options) => {
            options.HttpClientActions.Add(x => x.BaseAddress = new Uri("http://localhost/"));
            options.HttpMessageHandlerBuilderActions.Add(x => x.PrimaryHandler = new FailingHandler());
        });
        configure.Invoke(restEase);
        return services.BuildServiceProvider();
    }

    private static async Task<HttpStatusCode> GetStatusCode(IServiceProvider services, string clientName)
    {
        using var client = services.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
        using var response = await client.GetAsync("test");
        return response.StatusCode;
    }

    // Nested types

    public interface ITestClient
    {
        [Get("test")]
        public Task<string> Get();
    }

    private sealed class StatusCodeRecorder : DelegatingHandler
    {
        public HttpStatusCode? StatusCode { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            StatusCode = response.StatusCode;
            return response;
        }
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError) {
                Content = new StringContent("Oops."),
            });
    }
}
