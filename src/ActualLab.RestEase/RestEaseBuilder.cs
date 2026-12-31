using System.Globalization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using RestEase;
using ActualLab.RestEase.Internal;

namespace ActualLab.RestEase;

/// <summary>
/// Builder for configuring RestEase HTTP client services, including
/// serializers, message handlers, and typed API client registration.
/// </summary>
public readonly struct RestEaseBuilder
{
    private sealed class AddedTag;
    private static readonly ServiceDescriptor AddedTagDescriptor =
        new(typeof(AddedTag), new AddedTag());

    public IServiceCollection Services { get; }

    internal RestEaseBuilder(
        IServiceCollection services,
        Action<RestEaseBuilder>? configure)
    {
        Services = services;
        if (services.Contains(AddedTagDescriptor)) {
            configure?.Invoke(this);
            return;
        }

        // We want above Contains call to run in O(1), so...
        services.Insert(0, AddedTagDescriptor);

        // RestEaseHttpMessageHandler: AddClient adds it to the clients it registers
        services.AddHttpClient();
        services.AddSingleton(_ => RestEaseHttpMessageHandler.Options.Default);

        // ResponseDeserializer & RequestBodySerializer
        services.TryAddTransient<RequestQueryParamSerializer>(
            _ => new RestEaseRequestQueryParamSerializer());
        services.TryAddTransient<RequestBodySerializer>(
            _ => new RestEaseRequestBodySerializer());
        services.TryAddTransient<ResponseDeserializer>(
            _ => new RestEaseResponseDeserializer());

        configure?.Invoke(this);
    }

    // ConfigureXxx

    public RestEaseBuilder ConfigureHttpClient(
        Action<IServiceProvider, string?, HttpClientFactoryOptions> httpClientFactoryOptionsBuilder)
    {
        Services.Configure(httpClientFactoryOptionsBuilder);
        return this;
    }

    public RestEaseBuilder ConfigureHttpMessageHandler(
        Func<IServiceProvider, RestEaseHttpMessageHandler.Options> optionsFactory)
    {
        Services.AddSingleton(optionsFactory);
        return this;
    }

    // AddClient calls it, so it's needed only for the clients you create on your own
    public RestEaseBuilder AddHttpMessageHandler(string clientName)
    {
        Services.PostConfigure<HttpClientFactoryOptions>(clientName, AddHttpMessageHandler);
        return this;
    }

    // Affects every client IHttpClientFactory creates, including the ones unrelated to RestEase
    public RestEaseBuilder AddHttpMessageHandlerToAllClients()
    {
        Services.PostConfigureAll<HttpClientFactoryOptions>(AddHttpMessageHandler);
        return this;
    }

    public static RestClient CreateRestClient(IServiceProvider c, HttpClient httpClient)
        => new(httpClient) {
            FormatProvider = CultureInfo.InvariantCulture,
            RequestBodySerializer = c.GetRequiredService<RequestBodySerializer>(),
            ResponseDeserializer = c.GetRequiredService<ResponseDeserializer>(),
            RequestQueryParamSerializer = c.GetRequiredService<RequestQueryParamSerializer>(),
        };

    // User-defined client-side services

    public RestEaseBuilder AddClient<TClient>(
        string? clientName = null,
        ServiceLifetime lifetime = ServiceLifetime.Transient)
        => AddClient(typeof(TClient), clientName, lifetime);

    public RestEaseBuilder AddClient(
        Type clientType,
        string? clientName = null,
        ServiceLifetime lifetime = ServiceLifetime.Transient)
    {
        if (!(clientType is { IsInterface: true, IsVisible: true }))
            throw Errors.InterfaceTypeExpected(clientType, true, nameof(clientType));
        clientName ??= clientType.FullName ?? "";

        object Factory(IServiceProvider c) {
            var httpClientFactory = c.GetRequiredService<IHttpClientFactory>();
            var httpClient = httpClientFactory.CreateClient(clientName);
            var client = CreateRestClient(c, httpClient).For(clientType);
            return client;
        }

        var serviceCount = Services.Count;
        Services.TryAdd(new ServiceDescriptor(clientType, Factory, lifetime));
        return Services.Count == serviceCount
            ? this // The client is already registered, maybe with another name
            : AddHttpMessageHandler(clientName);
    }

    // Private methods

    // Used as a post-configure action: the handler must wrap the ones added by regular actions,
    // so e.g. a retry handler sees the HTTP 500 response rather than an exception
    private static void AddHttpMessageHandler(HttpClientFactoryOptions options)
        => options.HttpMessageHandlerBuilderActions.Add(static builder => {
            var handlers = builder.AdditionalHandlers;
            if (!handlers.Any(x => x is RestEaseHttpMessageHandler))
                handlers.Insert(0, builder.Services.CreateInstance<RestEaseHttpMessageHandler>());
        });
}
