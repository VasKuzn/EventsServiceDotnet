using BookingsService.Domain.Enums;

namespace BookingsService.Application.Interfaces;

public interface IEventsClient
{
    Task<bool> ExistsAsync(Guid eventId, CancellationToken ct);
    Task<SeatReservationOutcome> ReserveAsync(Guid eventId, Guid bookingId, CancellationToken ct);
    Task ReleaseAsync(Guid eventId, Guid bookingId, CancellationToken ct);
}
