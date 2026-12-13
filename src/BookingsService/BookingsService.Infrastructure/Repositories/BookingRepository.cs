using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;
using BookingsService.Infrastructure.DataAccess;
using Microsoft.EntityFrameworkCore;

namespace BookingsService.Infrastructure.Repositories;

public sealed class BookingRepository(BookingsDbContext dbContext) : IBookingRepository
{
    public async Task AddAsync(Booking booking, Func<IReadOnlyList<Guid>, Task> validateQuota, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var userKey = booking.UserId.ToString("D");
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({userKey}, 0))", ct);
        var activeEventIds = await dbContext.Bookings
            .Where(item => item.UserId == booking.UserId &&
                (item.Status == BookingStatus.Pending || item.Status == BookingStatus.Confirmed))
            .Select(item => item.EventId)
            .ToListAsync(ct);
        await validateQuota(activeEventIds);

        var entry = dbContext.Bookings.Add(booking);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        entry.State = EntityState.Detached;
    }

    public Task<Booking?> GetAsync(Guid bookingId, CancellationToken ct) =>
        dbContext.Bookings.AsNoTracking().SingleOrDefaultAsync(item => item.Id == bookingId, ct);

    public async Task<Booking?> ChangeAsync(Guid bookingId, Func<Booking, Task> change, CancellationToken ct)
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
            await change(booking);
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return booking;
        }
        finally
        {
            dbContext.Entry(booking).State = EntityState.Detached;
        }
    }

    public async Task<IReadOnlyList<Guid>> GetWorkIdsAsync(DateTime confirmBefore, CancellationToken ct) =>
        await dbContext.Bookings
            .Where(item => item.ReleasePending || (item.Status == BookingStatus.Pending && item.CreatedAt <= confirmBefore))
            .OrderBy(item => item.CreatedAt)
            .Select(item => item.Id)
            .ToListAsync(ct);

    public Task DeleteRejectedAsync(Guid bookingId, CancellationToken ct) =>
        dbContext.Bookings.Where(item => item.Id == bookingId && item.Status == BookingStatus.Rejected)
            .ExecuteDeleteAsync(ct);
}
