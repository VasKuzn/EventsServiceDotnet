using BookingsService.Application.Interfaces;
using BookingsService.Infrastructure.Clients;

namespace BookingsService.Presentation.Configuration;

internal static class ServiceClients
{
    public static void AddUsersClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpClient<IUsersClient, UsersClient>(client =>
        {
            client.BaseAddress = ReadUsersAddress(configuration);
            client.Timeout = TimeSpan.FromSeconds(3);
            client.DefaultRequestHeaders.Add("X-Internal-Key", configuration["InternalApi:Key"]);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    }

    public static Uri ReadUsersAddress(IConfiguration configuration)
    {
        if (!Uri.TryCreate(configuration["Services:Users"], UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(address.UserInfo) ||
            !string.IsNullOrEmpty(address.Query) || !string.IsNullOrEmpty(address.Fragment))
        {
            throw new InvalidOperationException("Services:Users must be an absolute HTTP or HTTPS URL.");
        }

        return new Uri(address.AbsoluteUri.TrimEnd('/') + "/");
    }
}
