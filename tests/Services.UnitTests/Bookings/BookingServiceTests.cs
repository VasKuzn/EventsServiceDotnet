using BookingsService.Application.Interfaces;
using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Application.Services;
using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;
using BookingsService.Domain.SystemExceptions;
using Moq;

namespace Services.UnitTests.Bookings;

public sealed class BookingServiceTests
{
    private readonly Mock<IBookingRepository> _bookings = new(MockBehavior.Strict);
    private readonly Mock<IUsersClient> _users = new(MockBehavior.Strict);
    private readonly Mock<IEventsClient> _events = new(MockBehavior.Strict);
    private readonly Guid _eventId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private BookingService Service => new(_bookings.Object, _users.Object, _events.Object);

    [Fact]
    public async Task CreateBookingAsync_MissingUserDoesNotWriteOrReserve()
    {
        _users.Setup(users => users.ExistsAsync(_userId, CancellationToken.None)).ReturnsAsync(false);

        await Assert.ThrowsAsync<UnauthenticatedException>(() => Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None));

        _bookings.VerifyNoOtherCalls();
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateBookingAsync_ReturnsPendingBookingWithSameIdAsReservation()
    {
        var storedBooking = ArrangeCreation();
        _events.Setup(events => events.ReserveAsync(_eventId, It.IsAny<Guid>(), CancellationToken.None))
            .ReturnsAsync(SeatReservationOutcome.Reserved);

        var booking = await Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None);

        Assert.Equal(storedBooking()!.Id, booking.Id);
        Assert.Equal(_eventId, booking.EventId);
        Assert.Equal(_userId, booking.UserId);
        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.ProcessedAt);
        _events.Verify(events => events.ReserveAsync(_eventId, booking.Id, CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(SeatReservationOutcome.EventMissing, typeof(NotFoundException))]
    [InlineData(SeatReservationOutcome.EventStarted, typeof(EventAlreadyStartedException))]
    [InlineData(SeatReservationOutcome.NoSeats, typeof(NoAvailableSeatsException))]
    [InlineData(SeatReservationOutcome.Released, typeof(BookingStateException))]
    public async Task CreateBookingAsync_RejectedReservationRemovesNewBooking(SeatReservationOutcome outcome, Type errorType)
    {
        var storedBooking = ArrangeCreation();
        _events.Setup(events => events.ReserveAsync(_eventId, It.IsAny<Guid>(), CancellationToken.None)).ReturnsAsync(outcome);
        _bookings.Setup(repo => repo.DeleteRejectedAsync(It.IsAny<Guid>(), CancellationToken.None)).Returns(Task.CompletedTask);

        await Assert.ThrowsAsync(errorType, () => Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None));

        var booking = storedBooking()!;
        Assert.Equal(BookingStatus.Rejected, booking.Status);
        Assert.Equal(outcome, booking.ReservationFailure);
        _bookings.Verify(repo => repo.DeleteRejectedAsync(booking.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CreateBookingAsync_ExhaustedQuotaStopsBeforeReserving()
    {
        var activeEventId = Guid.NewGuid();
        var storedBooking = ArrangeCreation(Enumerable.Repeat(activeEventId, 10).ToArray());
        _events.Setup(events => events.ExistsAsync(activeEventId, CancellationToken.None)).ReturnsAsync(true);

        await Assert.ThrowsAsync<ActiveBookingLimitExceededException>(() => Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None));

        Assert.Null(storedBooking());
        _events.Verify(events => events.ExistsAsync(activeEventId, CancellationToken.None), Times.Once);
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateBookingAsync_ExcludesDeletedEventsFromQuota()
    {
        var deletedEventId = Guid.NewGuid();
        ArrangeCreation(Enumerable.Repeat(deletedEventId, 10).ToArray());
        _events.Setup(events => events.ExistsAsync(deletedEventId, CancellationToken.None)).ReturnsAsync(false);
        _events.Setup(events => events.ReserveAsync(_eventId, It.IsAny<Guid>(), CancellationToken.None))
            .ReturnsAsync(SeatReservationOutcome.Reserved);

        var result = await Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None);

        Assert.Equal(_eventId, result.EventId);
        Assert.Equal(BookingStatus.Pending, result.Status);
    }

    [Fact]
    public async Task CreateBookingAsync_LeavesBookingPendingOnTemporaryFailure()
    {
        var storedBooking = ArrangeCreation();
        _events.Setup(events => events.ReserveAsync(_eventId, It.IsAny<Guid>(), CancellationToken.None))
            .ThrowsAsync(new DependencyUnavailableException("Events"));

        var result = await Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None);

        Assert.Equal(storedBooking()!.Id, result.Id);
        Assert.Equal(BookingStatus.Pending, result.Status);
        Assert.Null(result.ProcessedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetBookingByIdAsync_OwnerAndAdminCanRead(bool admin)
    {
        var booking = Booking.Create(_eventId, _userId);
        booking.Confirm(booking.CreatedAt.AddSeconds(1));
        _bookings.Setup(repo => repo.GetAsync(booking.Id, CancellationToken.None)).ReturnsAsync(booking);
        _events.Setup(events => events.ExistsAsync(_eventId, CancellationToken.None)).ReturnsAsync(true);

        var result = await Service.GetBookingByIdAsync(booking.Id, admin ? Guid.NewGuid() : _userId,
            admin ? UserRole.Admin : UserRole.User, CancellationToken.None);

        Assert.Equal(booking.Id, result.Id);
        Assert.Equal(_userId, result.UserId);
        Assert.Equal(BookingStatus.Confirmed, result.Status);
        Assert.Equal(booking.ProcessedAt, result.ProcessedAt);
    }

    [Fact]
    public async Task GetBookingByIdAsync_DeniesStrangerBeforeLookingUpEvent()
    {
        var booking = Booking.Create(_eventId, _userId);
        _bookings.Setup(repo => repo.GetAsync(booking.Id, CancellationToken.None)).ReturnsAsync(booking);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service.GetBookingByIdAsync(booking.Id, Guid.NewGuid(), UserRole.User, CancellationToken.None));

        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetBookingByIdAsync_MissingBookingReturnsNotFound()
    {
        var id = Guid.NewGuid();
        _bookings.Setup(repo => repo.GetAsync(id, CancellationToken.None)).ReturnsAsync((Booking?)null);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Service.GetBookingByIdAsync(id, _userId, UserRole.User, CancellationToken.None));
    }

    [Fact]
    public async Task CancelBookingAsync_DeniesStrangerWithoutChangingBooking()
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(() => booking);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service.CancelBookingAsync(booking.Id, Guid.NewGuid(), UserRole.User, CancellationToken.None));

        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.False(booking.ReleasePending);
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CancelBookingAsync_ReleaseRunsOnlyOnceAcrossRepeatedCalls()
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(() => booking);
        _events.Setup(events => events.ExistsAsync(_eventId, CancellationToken.None)).ReturnsAsync(true);
        _events.Setup(events => events.ReleaseAsync(_eventId, booking.Id, CancellationToken.None)).Returns(Task.CompletedTask);

        await Service.CancelBookingAsync(booking.Id, _userId, UserRole.User, CancellationToken.None);
        await Service.CancelBookingAsync(booking.Id, Guid.NewGuid(), UserRole.Admin, CancellationToken.None);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.False(booking.ReleasePending);
        _events.Verify(events => events.ReleaseAsync(_eventId, booking.Id, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task CancelBookingAsync_LeavesPendingReleaseForWorkerAfterFailure()
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(() => booking);
        _events.Setup(events => events.ExistsAsync(_eventId, CancellationToken.None)).ReturnsAsync(true);
        _events.SetupSequence(events => events.ReleaseAsync(_eventId, booking.Id, CancellationToken.None))
            .ThrowsAsync(new DependencyUnavailableException("Events"))
            .Returns(Task.CompletedTask);

        await Service.CancelBookingAsync(booking.Id, _userId, UserRole.User, CancellationToken.None);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.True(booking.ReleasePending);

        await Service.ProcessAsync(booking.Id, CancellationToken.None);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.False(booking.ReleasePending);
        _events.Verify(events => events.ReleaseAsync(_eventId, booking.Id, CancellationToken.None), Times.Exactly(2));
    }

    [Theory]
    [InlineData(SeatReservationOutcome.Reserved, BookingStatus.Confirmed)]
    [InlineData(SeatReservationOutcome.EventMissing, BookingStatus.Rejected)]
    public async Task ProcessAsync_TransitionsPendingBookingAccordingToReservationResult(
        SeatReservationOutcome outcome, BookingStatus status)
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(() => booking);
        _events.Setup(events => events.ReserveAsync(_eventId, booking.Id, CancellationToken.None)).ReturnsAsync(outcome);

        await Service.ProcessAsync(booking.Id, CancellationToken.None);
        await Service.ProcessAsync(booking.Id, CancellationToken.None);

        Assert.Equal(status, booking.Status);
        Assert.NotNull(booking.ProcessedAt);
        _events.Verify(events => events.ReserveAsync(_eventId, booking.Id, CancellationToken.None), Times.Once);
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ProcessAsync_TemporaryFailureKeepsBookingPending()
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(() => booking);
        _events.Setup(events => events.ReserveAsync(_eventId, booking.Id, CancellationToken.None))
            .ThrowsAsync(new DependencyUnavailableException("Events"));

        await Assert.ThrowsAsync<DependencyUnavailableException>(() => Service.ProcessAsync(booking.Id, CancellationToken.None));

        Assert.Equal(BookingStatus.Pending, booking.Status);
        Assert.Null(booking.ProcessedAt);
    }

    [Fact]
    public async Task ProcessAsync_MissingBookingSkipsReservation()
    {
        ArrangeChanges(() => null);

        await Service.ProcessAsync(Guid.NewGuid(), CancellationToken.None);

        _events.VerifyNoOtherCalls();
    }

    private Func<Booking?> ArrangeCreation(IReadOnlyList<Guid>? activeEventIds = null)
    {
        Booking? storedBooking = null;
        _users.Setup(users => users.ExistsAsync(_userId, CancellationToken.None)).ReturnsAsync(true);
        _bookings.Setup(repo => repo.AddAsync(It.IsAny<Booking>(), It.IsAny<Func<IReadOnlyList<Guid>, Task>>(), CancellationToken.None))
            .Returns(async (Booking booking, Func<IReadOnlyList<Guid>, Task> validateQuota, CancellationToken _) =>
            {
                await validateQuota(activeEventIds ?? []);
                storedBooking = booking;
            });
        ArrangeChanges(() => storedBooking);
        return () => storedBooking;
    }

    private void ArrangeChanges(Func<Booking?> existingBooking)
    {
        _bookings.Setup(repo => repo.ChangeAsync(It.IsAny<Guid>(), It.IsAny<Func<Booking, Task>>(), CancellationToken.None))
            .Returns(async (Guid id, Func<Booking, Task> change, CancellationToken _) =>
            {
                var booking = existingBooking();
                if (booking is null || booking.Id != id)
                    return null;

                await change(booking);
                return booking;
            });
    }
}
