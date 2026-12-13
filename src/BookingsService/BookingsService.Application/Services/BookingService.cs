using BookingsService.Application.DataTransferObjects.Bookings;
using BookingsService.Application.Interfaces;
using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;
using BookingsService.Domain.SystemExceptions;

namespace BookingsService.Application.Services;

public sealed class BookingService(IBookingRepository bookings, IUsersClient users) : IBookingService
{
    private const int ActiveBookingLimit = 10;

    public async Task<BookingResponseDto> CreateBookingAsync(Guid eventId, Guid userId, CancellationToken ct)
    {
        if (!await users.ExistsAsync(userId, ct))
            throw new UnauthenticatedException();

        var booking = Booking.Create(eventId, userId);
        await bookings.AddAsync(booking, ActiveBookingLimit, ct);
        return BookingResponseDto.FromEntity(booking);
    }

    public async Task<BookingResponseDto> GetBookingByIdAsync(Guid bookingId, Guid userId, UserRole role, CancellationToken ct)
    {
        var booking = await bookings.GetAsync(bookingId, ct) ?? throw NotFound(bookingId);
        EnsureBookingAccess(booking, userId, role);
        return BookingResponseDto.FromEntity(booking);
    }

    public async Task CancelBookingAsync(Guid bookingId, Guid userId, UserRole role, CancellationToken ct)
    {
        _ = await bookings.ChangeAsync(bookingId, booking =>
        {
            EnsureBookingAccess(booking, userId, role);
            if (booking.Status != BookingStatus.Cancelled)
                booking.Cancel(DateTime.UtcNow);
        }, ct) ?? throw NotFound(bookingId);
    }

    public Task<IReadOnlyList<Guid>> GetWorkIdsAsync(CancellationToken ct) =>
        bookings.GetPendingIdsAsync(DateTime.UtcNow.AddSeconds(-2), ct);

    public Task ProcessAsync(Guid bookingId, CancellationToken ct) =>
        bookings.ChangeAsync(bookingId, booking =>
        {
            if (booking.Status == BookingStatus.Pending)
                booking.Confirm(DateTime.UtcNow);
        }, ct);

    private static void EnsureBookingAccess(Booking booking, Guid userId, UserRole role)
    {
        if (userId == Guid.Empty || (booking.UserId != userId && role != UserRole.Admin))
            throw new ForbiddenException();
    }

    private static NotFoundException NotFound(Guid bookingId) => new($"Booking with ID {bookingId} not found.");
}
