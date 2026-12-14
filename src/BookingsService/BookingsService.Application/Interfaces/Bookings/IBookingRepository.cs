using BookingsService.Domain.Models;

namespace BookingsService.Application.Interfaces.Bookings;

public interface IBookingRepository
{
    Task AddAsync(Booking booking, int activeBookingLimit, CancellationToken ct);
    Task<Booking?> GetAsync(Guid bookingId, CancellationToken ct);
    // Status changes and their outgoing notifications are committed together.
    Task<Booking?> ChangeAsync(Guid bookingId, Action<Booking> change, CancellationToken ct);
    Task<IReadOnlyList<Guid>> GetPendingIdsAsync(DateTime confirmBefore, CancellationToken ct);
}
