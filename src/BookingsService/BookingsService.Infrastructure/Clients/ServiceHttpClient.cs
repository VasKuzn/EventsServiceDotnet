using BookingsService.Application.Interfaces;
using System.Net;

namespace BookingsService.Infrastructure.Clients;

internal static class ServiceHttpClient
{
    internal static async Task<HttpStatusCode> GetStatusAsync(
        HttpClient client, HttpMethod method, string path, string service, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return response.StatusCode;
        }
        catch (HttpRequestException ex)
        {
            throw new DependencyUnavailableException(service, ex);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new DependencyUnavailableException(service, ex);
        }
    }

    internal static DependencyUnavailableException UnexpectedStatus(string service, HttpStatusCode status) =>
        new(service, new HttpRequestException($"Unexpected response from {service}: {(int)status}.", null, status));
}
