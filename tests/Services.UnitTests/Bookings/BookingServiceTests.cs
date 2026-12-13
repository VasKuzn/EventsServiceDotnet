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
    private readonly Guid _eventId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private BookingService Service => new(_bookings.Object, _users.Object);

    [Fact]
    public async Task CreateBookingAsync_MissingUserDoesNotWriteBooking()
    {
        _users.Setup(users => users.ExistsAsync(_userId, CancellationToken.None)).ReturnsAsync(false);

        await Assert.ThrowsAsync<UnauthenticatedException>(() => Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None));

        _bookings.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateBookingAsync_StoresPendingBookingWithTheUserQuota()
    {
        Booking? storedBooking = null;
        _users.Setup(users => users.ExistsAsync(_userId, CancellationToken.None)).ReturnsAsync(true);
        _bookings.Setup(repo => repo.AddAsync(It.IsAny<Booking>(), 10, CancellationToken.None))
            .Callback((Booking booking, int _, CancellationToken _) => storedBooking = booking)
            .Returns(Task.CompletedTask);

        var result = await Service.CreateBookingAsync(_eventId, _userId, CancellationToken.None);

        Assert.NotNull(storedBooking);
        Assert.Equal(storedBooking.Id, result.Id);
        Assert.Equal(_eventId, result.EventId);
        Assert.Equal(_userId, result.UserId);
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

        var result = await Service.GetBookingByIdAsync(booking.Id, admin ? Guid.NewGuid() : _userId,
            admin ? UserRole.Admin : UserRole.User, CancellationToken.None);

        Assert.Equal(booking.Id, result.Id);
        Assert.Equal(_userId, result.UserId);
        Assert.Equal(BookingStatus.Confirmed, result.Status);
        Assert.Equal(booking.ProcessedAt, result.ProcessedAt);
    }

    [Fact]
    public async Task GetBookingByIdAsync_DeniesStranger()
    {
        var booking = Booking.Create(_eventId, _userId);
        _bookings.Setup(repo => repo.GetAsync(booking.Id, CancellationToken.None)).ReturnsAsync(booking);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service.GetBookingByIdAsync(booking.Id, Guid.NewGuid(), UserRole.User, CancellationToken.None));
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
        ArrangeChanges(booking);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service.CancelBookingAsync(booking.Id, Guid.NewGuid(), UserRole.User, CancellationToken.None));

        Assert.Equal(BookingStatus.Pending, booking.Status);
    }

    [Fact]
    public async Task CancelBookingAsync_LeavesStateAndProcessingTimeStableAcrossRepeatedCalls()
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(booking);

        await Service.CancelBookingAsync(booking.Id, _userId, UserRole.User, CancellationToken.None);
        var processedAt = booking.ProcessedAt;
        await Service.CancelBookingAsync(booking.Id, Guid.NewGuid(), UserRole.Admin, CancellationToken.None);
        await Service.ProcessAsync(booking.Id, CancellationToken.None);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.NotNull(processedAt);
        Assert.Equal(processedAt, booking.ProcessedAt);
    }

    [Fact]
    public async Task ProcessAsync_ConfirmsPendingBookingOnce()
    {
        var booking = Booking.Create(_eventId, _userId);
        ArrangeChanges(booking);

        await Service.ProcessAsync(booking.Id, CancellationToken.None);
        var processedAt = booking.ProcessedAt;
        await Service.ProcessAsync(booking.Id, CancellationToken.None);

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.NotNull(processedAt);
        Assert.Equal(processedAt, booking.ProcessedAt);
    }

    [Fact]
    public async Task ProcessAsync_MissingBookingIsIgnored()
    {
        var id = Guid.NewGuid();
        _bookings.Setup(repo => repo.ChangeAsync(id, It.IsAny<Action<Booking>>(), CancellationToken.None))
            .ReturnsAsync((Booking?)null);

        await Service.ProcessAsync(id, CancellationToken.None);
    }

    private void ArrangeChanges(Booking booking)
    {
        _bookings.Setup(repo => repo.ChangeAsync(booking.Id, It.IsAny<Action<Booking>>(), CancellationToken.None))
            .ReturnsAsync((Guid _, Action<Booking> change, CancellationToken _) =>
            {
                change(booking);
                return booking;
            });
    }
}
