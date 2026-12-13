using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;
using BookingsService.Domain.SystemExceptions;

namespace Services.UnitTests.Bookings;

public sealed class BookingTests
{
    [Fact]
    public void Create_SetsOwnerAndEventOnPendingBooking()
    {
        var eventId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var booking = Booking.Create(eventId, userId);

        Assert.NotEqual(Guid.Empty, booking.Id);
        Assert.NotEqual(booking.Id, Booking.Create(eventId, userId).Id);
        Assert.Equal(eventId, booking.EventId);
        Assert.Equal(userId, booking.UserId);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.ProcessedAt);
    }

    [Fact]
    public void Confirm_SetsStatusAndTime_AndRejectsAnotherTransition()
    {
        var booking = Booking.Create(Guid.NewGuid(), Guid.NewGuid());
        var processedAt = booking.CreatedAt.AddSeconds(1);

        booking.Confirm(processedAt);

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(processedAt, booking.ProcessedAt);
        Assert.Throws<BookingStateException>(() => booking.Confirm(processedAt));
        Assert.Throws<BookingStateException>(() => booking.Reject(processedAt, SeatReservationOutcome.NoSeats));
    }

    [Fact]
    public void Reject_RecordsReasonAndTime_AndDisallowsCancellation()
    {
        var booking = Booking.Create(Guid.NewGuid(), Guid.NewGuid());
        var processedAt = booking.CreatedAt.AddSeconds(1);

        booking.Reject(processedAt, SeatReservationOutcome.EventMissing);

        Assert.Equal(BookingStatus.Rejected, booking.Status);
        Assert.Equal(processedAt, booking.ProcessedAt);
        Assert.Equal(SeatReservationOutcome.EventMissing, booking.ReservationFailure);
        Assert.False(booking.ReleasePending);
        Assert.Throws<BookingStateException>(() => booking.Cancel(processedAt));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_ActiveBooking_RecordsPendingRelease(bool confirmed)
    {
        var booking = Booking.Create(Guid.NewGuid(), Guid.NewGuid());
        if (confirmed)
            booking.Confirm(booking.CreatedAt.AddSeconds(1));
        var cancelledAt = booking.CreatedAt.AddSeconds(2);

        booking.Cancel(cancelledAt);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal(cancelledAt, booking.ProcessedAt);
        Assert.True(booking.ReleasePending);
        Assert.Throws<BookingStateException>(() => booking.Cancel(cancelledAt));

        booking.MarkSeatReleased();

        Assert.False(booking.ReleasePending);
        Assert.Equal(BookingStatus.Cancelled, booking.Status);
    }
}
