using BookingsService.Application.Interfaces;
using System.Net;

namespace BookingsService.Infrastructure.Clients;

public sealed class UsersClient(HttpClient client) : IUsersClient
{
    public async Task<bool> ExistsAsync(Guid userId, CancellationToken ct)
    {
        var status = await ServiceHttpClient.GetStatusAsync(client, HttpMethod.Get, $"internal/users/{userId}", "Users", ct);
        return status switch
        {
            HttpStatusCode.NoContent => true,
            HttpStatusCode.NotFound => false,
            _ => throw ServiceHttpClient.UnexpectedStatus("Users", status)
        };
    }
}
