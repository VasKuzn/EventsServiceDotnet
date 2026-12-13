using BookingsService.Application.Interfaces;
using BookingsService.Infrastructure.Clients;

namespace BookingsService.Presentation.Configuration;

internal static class ServiceClients
{
    public static void AddServiceClients(this IServiceCollection services, IConfiguration configuration)
    {
        AddClient<IUsersClient, UsersClient>("Users");
        AddClient<IEventsClient, EventsClient>("Events");

        void AddClient<TClient, TImplementation>(string name)
            where TClient : class
            where TImplementation : class, TClient
        {
            services.AddHttpClient<TClient, TImplementation>(client =>
            {
                client.BaseAddress = ReadAddress(configuration, name);
                client.Timeout = TimeSpan.FromSeconds(3);
                client.DefaultRequestHeaders.Add("X-Internal-Key", configuration["InternalApi:Key"]);
            }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        }
    }

    public static void ValidateServiceAddresses(this IConfiguration configuration)
    {
        ReadAddress(configuration, "Users");
        ReadAddress(configuration, "Events");
    }

    private static Uri ReadAddress(IConfiguration configuration, string name)
    {
        if (!Uri.TryCreate(configuration[$"Services:{name}"], UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(address.UserInfo) ||
            !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
        {
            throw new InvalidOperationException($"Services:{name} must be an absolute HTTP or HTTPS URL.");
        }

        return new Uri(address.AbsoluteUri.TrimEnd('/') + "/");
    }
}
