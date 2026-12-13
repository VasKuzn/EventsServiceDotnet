using BookingsService.Application.Interfaces;
using BookingsService.Domain.Enums;
using System.Net;

namespace BookingsService.Infrastructure.Clients;

public sealed class EventsClient(HttpClient client) : IEventsClient
{
    private const string Service = "Events";

    public async Task<bool> ExistsAsync(Guid eventId, CancellationToken ct)
    {
        var status = await ServiceHttpClient.GetStatusAsync(client, HttpMethod.Get, $"internal/events/{eventId}", Service, ct);
        return status switch
        {
            HttpStatusCode.NoContent => true,
            HttpStatusCode.NotFound => false,
            _ => throw ServiceHttpClient.UnexpectedStatus(Service, status)
        };
    }

    public async Task<SeatReservationOutcome> ReserveAsync(Guid eventId, Guid bookingId, CancellationToken ct)
    {
        var status = await ServiceHttpClient.GetStatusAsync(client, HttpMethod.Put,
            $"internal/events/{eventId}/reservations/{bookingId}", Service, ct);
        return status switch
        {
            HttpStatusCode.NoContent => SeatReservationOutcome.Reserved,
            HttpStatusCode.NotFound => SeatReservationOutcome.EventMissing,
            HttpStatusCode.BadRequest => SeatReservationOutcome.EventStarted,
            HttpStatusCode.Conflict => SeatReservationOutcome.NoSeats,
            HttpStatusCode.Gone => SeatReservationOutcome.Released,
            _ => throw ServiceHttpClient.UnexpectedStatus(Service, status)
        };
    }

    public async Task ReleaseAsync(Guid eventId, Guid bookingId, CancellationToken ct)
    {
        var status = await ServiceHttpClient.GetStatusAsync(client, HttpMethod.Delete,
            $"internal/events/{eventId}/reservations/{bookingId}", Service, ct);
        if (status != HttpStatusCode.NoContent)
            throw ServiceHttpClient.UnexpectedStatus(Service, status);
    }
}
