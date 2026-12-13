using BookingsService.Application.DataTransferObjects.Bookings;
using BookingsService.Application.Interfaces;
using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;
using BookingsService.Domain.SystemExceptions;

namespace BookingsService.Application.Services;

public sealed class BookingService(IBookingRepository bookings, IUsersClient users, IEventsClient events) : IBookingService
{
    private const int ActiveBookingLimit = 10;

    public async Task<BookingResponseDto> CreateBookingAsync(Guid eventId, Guid userId, CancellationToken ct)
    {
        if (!await users.ExistsAsync(userId, ct))
            throw new UnauthenticatedException();

        var booking = Booking.Create(eventId, userId);
        await bookings.AddAsync(booking, ids => ValidateQuotaAsync(ids, ct), ct);

        try
        {
            booking = await bookings.ChangeAsync(booking.Id, item => ReserveAsync(item, confirm: false, ct), ct)
                ?? throw NotFound(booking.Id);
        }
        catch (DependencyUnavailableException)
        {
            // The booking is persisted. The worker will retry with the same reservation ID.
            return BookingResponseDto.FromEntity(booking);
        }

        if (booking.ReservationFailure is null)
            return BookingResponseDto.FromEntity(booking);

        await bookings.DeleteRejectedAsync(booking.Id, ct);
        throw booking.ReservationFailure switch
        {
            SeatReservationOutcome.EventMissing => new NotFoundException($"Event with ID {eventId} not found."),
            SeatReservationOutcome.EventStarted => new EventAlreadyStartedException(),
            SeatReservationOutcome.NoSeats => new NoAvailableSeatsException(),
            _ => new BookingStateException($"Reservation for booking {booking.Id} has already been released.")
        };
    }

    public async Task<BookingResponseDto> GetBookingByIdAsync(Guid bookingId, Guid userId, UserRole role, CancellationToken ct)
    {
        var booking = await bookings.GetAsync(bookingId, ct) ?? throw NotFound(bookingId);
        EnsureBookingAccess(booking, userId, role);
        await EnsureEventExistsAsync(booking, ct);
        return BookingResponseDto.FromEntity(booking);
    }

    public async Task CancelBookingAsync(Guid bookingId, Guid userId, UserRole role, CancellationToken ct)
    {
        var booking = await bookings.ChangeAsync(bookingId, async item =>
        {
            EnsureBookingAccess(item, userId, role);
            await EnsureEventExistsAsync(item, ct);
            if (item.Status != BookingStatus.Cancelled)
                item.Cancel(DateTime.UtcNow);
        }, ct) ?? throw NotFound(bookingId);

        if (!booking.ReleasePending)
            return;

        try
        {
            await bookings.ChangeAsync(bookingId, item => ReleaseAsync(item, ct), ct);
        }
        catch (DependencyUnavailableException)
        {
            // The worker retries until Events acknowledges the release.
        }
    }

    public Task<IReadOnlyList<Guid>> GetWorkIdsAsync(CancellationToken ct) =>
        bookings.GetWorkIdsAsync(DateTime.UtcNow.AddSeconds(-2), ct);

    public Task ProcessAsync(Guid bookingId, CancellationToken ct) =>
        bookings.ChangeAsync(bookingId, async booking =>
        {
            if (booking.ReleasePending)
                await ReleaseAsync(booking, ct);
            else
                await ReserveAsync(booking, confirm: true, ct);
        }, ct);

    private async Task ReserveAsync(Booking booking, bool confirm, CancellationToken ct)
    {
        if (booking.Status != BookingStatus.Pending)
            return;

        var outcome = await events.ReserveAsync(booking.EventId, booking.Id, ct);
        if (outcome != SeatReservationOutcome.Reserved)
            booking.Reject(DateTime.UtcNow, outcome);
        else if (confirm)
            booking.Confirm(DateTime.UtcNow);
    }

    private async Task ReleaseAsync(Booking booking, CancellationToken ct)
    {
        if (!booking.ReleasePending)
            return;

        await events.ReleaseAsync(booking.EventId, booking.Id, ct);
        booking.MarkSeatReleased();
    }

    private async Task ValidateQuotaAsync(IReadOnlyList<Guid> activeEventIds, CancellationToken ct)
    {
        if (activeEventIds.Count < ActiveBookingLimit)
            return;

        var activeCount = 0;
        foreach (var group in activeEventIds.GroupBy(id => id))
        {
            if (await events.ExistsAsync(group.Key, ct))
                activeCount += group.Count();

            if (activeCount >= ActiveBookingLimit)
                throw new ActiveBookingLimitExceededException(ActiveBookingLimit);
        }
    }

    private async Task EnsureEventExistsAsync(Booking booking, CancellationToken ct)
    {
        try
        {
            if (!await events.ExistsAsync(booking.EventId, ct))
                throw NotFound(booking.Id);
        }
        catch (DependencyUnavailableException)
        {
            // Locally stored bookings can still be read or cancelled while Events is unavailable.
        }
    }

    private static void EnsureBookingAccess(Booking booking, Guid userId, UserRole role)
    {
        if (userId == Guid.Empty || (booking.UserId != userId && role != UserRole.Admin))
            throw new ForbiddenException();
    }

    private static NotFoundException NotFound(Guid bookingId) => new($"Booking with ID {bookingId} not found.");
}
