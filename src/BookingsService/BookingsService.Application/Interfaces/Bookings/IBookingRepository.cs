using BookingsService.Domain.Models;

namespace BookingsService.Application.Interfaces.Bookings;

public interface IBookingRepository
{
    Task AddAsync(Booking booking, Func<IReadOnlyList<Guid>, Task> validateQuota, CancellationToken ct);
    Task<Booking?> GetAsync(Guid bookingId, CancellationToken ct);
    Task<Booking?> ChangeAsync(Guid bookingId, Func<Booking, Task> change, CancellationToken ct);
    Task DeleteRejectedAsync(Guid bookingId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> GetWorkIdsAsync(DateTime confirmBefore, CancellationToken ct);
}
