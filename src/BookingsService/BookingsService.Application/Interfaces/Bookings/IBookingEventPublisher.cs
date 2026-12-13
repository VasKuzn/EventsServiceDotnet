using EventsService.Contracts;

namespace BookingsService.Application.Interfaces.Bookings;

public interface IBookingEventPublisher
{
    Task PublishAsync(BookingConfirmed notification, CancellationToken ct);
    Task PublishAsync(BookingCancelled notification, CancellationToken ct);
}
