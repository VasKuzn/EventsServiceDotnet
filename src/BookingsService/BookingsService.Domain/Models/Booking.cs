using BookingsService.Domain.Enums;
using BookingsService.Domain.SystemExceptions;

namespace BookingsService.Domain.Models
{
    public sealed class Booking
    {
        public Guid Id { get; private set; }

        public Guid EventId { get; private set; }

        public Guid UserId { get; private set; }

        public BookingStatus Status { get; private set; }

        public DateTime CreatedAt { get; private set; }

        public DateTime? ProcessedAt { get; private set; }

        public SeatReservationOutcome? ReservationFailure { get; private set; }

        public bool ReleasePending { get; private set; }

        private Booking(Guid id, Guid eventId, Guid userId, BookingStatus status, DateTime createdAt, DateTime? processedat)
        {
            Id = id;
            EventId = eventId;
            UserId = userId;
            Status = status;
            CreatedAt = createdAt;
            ProcessedAt = processedat;
        }
        private Booking() { }

        public static Booking Create(Guid eventId, Guid userId)
        {
            return new Booking(Guid.NewGuid(), eventId, userId, BookingStatus.Pending, DateTime.UtcNow, null);
        }

        public void Confirm(DateTime processedAt)
        {
            if (Status != BookingStatus.Pending)
                throw new BookingStateException($"Cannot confirm booking {Id} in status {Status}.");

            Status = BookingStatus.Confirmed;
            ProcessedAt = processedAt;
        }

        public void Reject(DateTime processedAt, SeatReservationOutcome failure)
        {
            if (Status != BookingStatus.Pending)
                throw new BookingStateException($"Cannot reject booking {Id} in status {Status}.");

            Status = BookingStatus.Rejected;
            ProcessedAt = processedAt;
            ReservationFailure = failure;
        }

        public void Cancel(DateTime processedAt)
        {
            if (Status is not (BookingStatus.Pending or BookingStatus.Confirmed))
                throw new BookingStateException($"Cannot cancel booking {Id} in status {Status}.");

            Status = BookingStatus.Cancelled;
            ProcessedAt = processedAt;
            ReleasePending = true;
        }

        public void MarkSeatReleased() => ReleasePending = false;
    }
}
