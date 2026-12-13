namespace EventsService.Domain.Models;

public sealed class SeatReservation(Guid eventId, Guid bookingId, bool isReleased)
{
    public Guid EventId { get; private set; } = eventId;
    public Guid BookingId { get; private set; } = bookingId;
    public bool IsReleased { get; private set; } = isReleased;

    public void Release() => IsReleased = true;
}
