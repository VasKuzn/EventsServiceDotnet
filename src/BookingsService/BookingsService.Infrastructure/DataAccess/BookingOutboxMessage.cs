using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;

namespace BookingsService.Infrastructure.DataAccess;

internal sealed class BookingOutboxMessage
{
    public long Id { get; private set; }
    public Guid BookingId { get; private set; }
    public Guid EventId { get; private set; }
    public Guid UserId { get; private set; }
    public BookingStatus Status { get; private set; }
    public DateTime OccurredAt { get; private set; }

    private BookingOutboxMessage() { }

    public BookingOutboxMessage(Booking booking)
    {
        BookingId = booking.Id;
        EventId = booking.EventId;
        UserId = booking.UserId;
        Status = booking.Status;
        OccurredAt = booking.ProcessedAt
            ?? throw new InvalidOperationException("The booking must have been processed before queuing a notification.");
    }
}
