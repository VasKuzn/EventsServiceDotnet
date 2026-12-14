using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;
using BookingsService.Domain.SystemExceptions;
using BookingsService.Infrastructure.DataAccess;
using Microsoft.EntityFrameworkCore;

namespace BookingsService.Infrastructure.Repositories;

public sealed class BookingRepository(BookingsDbContext dbContext) : IBookingRepository
{
    public async Task AddAsync(Booking booking, int activeBookingLimit, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var userKey = booking.UserId.ToString("D");
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({userKey}, 0))", ct);
        var activeCount = await dbContext.Bookings.CountAsync(item => item.UserId == booking.UserId &&
            (item.Status == BookingStatus.Pending || item.Status == BookingStatus.Confirmed), ct);
        if (activeCount >= activeBookingLimit)
            throw new ActiveBookingLimitExceededException(activeBookingLimit);

        var entry = dbContext.Bookings.Add(booking);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        entry.State = EntityState.Detached;
    }

    public Task<Booking?> GetAsync(Guid bookingId, CancellationToken ct) =>
        dbContext.Bookings.AsNoTracking().SingleOrDefaultAsync(item => item.Id == bookingId, ct);

    public async Task<Booking?> ChangeAsync(Guid bookingId, Action<Booking> change, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var rows = await dbContext.Bookings
            .FromSql($"SELECT * FROM bookings WHERE id = {bookingId} FOR UPDATE")
            .ToListAsync(ct);
        var booking = rows.SingleOrDefault();
        if (booking is null)
            return null;

        try
        {
            var previousStatus = booking.Status;
            change(booking);
            if (booking.Status != previousStatus && booking.Status is (BookingStatus.Confirmed or BookingStatus.Cancelled))
                dbContext.BookingOutbox.Add(new BookingOutboxMessage(booking));

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return booking;
        }
        finally
        {
            dbContext.Entry(booking).State = EntityState.Detached;
        }
    }

    public async Task<IReadOnlyList<Guid>> GetPendingIdsAsync(DateTime confirmBefore, CancellationToken ct) =>
        await dbContext.Bookings
            .Where(item => item.Status == BookingStatus.Pending && item.CreatedAt <= confirmBefore)
            .OrderBy(item => item.CreatedAt)
            .Select(item => item.Id)
            .ToListAsync(ct);
}
