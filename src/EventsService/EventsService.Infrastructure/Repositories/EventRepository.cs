using EventsService.Application.Interfaces.Events;
using EventsService.Domain.Models;
using EventsService.Domain.SystemExceptions;
using EventsService.Infrastructure.DataAccess;
using Microsoft.EntityFrameworkCore;

namespace EventsService.Infrastructure.Repositories
{
    public sealed class EventRepository(EventsDbContext dbContext) : IEventRepository
    {
        public async Task<bool> ReserveSeatsAsync(
            Guid eventId, Guid bookingId, int seatCount, DateTime confirmedAtUtc, CancellationToken ct)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            var bookedEvent = await GetForUpdateAsync(eventId, ct)
                ?? throw new NotFoundException($"Event with ID {eventId} not found.");
            var reservation = await dbContext.SeatReservations.FindAsync([eventId, bookingId], ct);
            if (reservation is not null)
                return !reservation.IsReleased;

            bookedEvent.ReserveSeats(confirmedAtUtc, seatCount);
            dbContext.SeatReservations.Add(new SeatReservation(eventId, bookingId, isReleased: false, seatCount));
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }

        public async Task<bool> ReleaseSeatsAsync(Guid eventId, Guid bookingId, CancellationToken ct)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            var bookedEvent = await GetForUpdateAsync(eventId, ct);
            if (bookedEvent is null)
                return false;

            var reservation = await dbContext.SeatReservations.FindAsync([eventId, bookingId], ct);
            if (reservation is { IsReleased: true })
                return true;

            if (reservation is null)
            {
                // The cancellation topic can be consumed before the confirmation topic.
                dbContext.SeatReservations.Add(new SeatReservation(eventId, bookingId, isReleased: true, seatCount: 1));
            }
            else
            {
                bookedEvent.ReleaseSeats(reservation.SeatCount);
                reservation.Release();
            }

            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return true;
        }

        public async Task<Event> CreateEventAsync(Event eventEntity, CancellationToken ct)
        {
            await dbContext.AddAsync(eventEntity, ct);

            await dbContext.SaveChangesAsync(ct);

            return eventEntity;
        }

        public async Task<bool> DeleteEventAsync(Guid id, CancellationToken ct)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            var eventEntity = await GetForUpdateAsync(id, ct);
            if (eventEntity is null)
            {
                return false;
            }

            dbContext.Events.Remove(eventEntity);
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return true;
        }

        public async Task<Event?> GetEventAsync(Guid id, CancellationToken ct)
        {
            return await dbContext.Events.FirstOrDefaultAsync(e => e.Id == id, ct);
        }

        public async Task<IReadOnlyList<Event>> GetTopEventsAsync(CancellationToken ct)
        {
            return await dbContext.Events.AsNoTracking()
                .Where(e => e.TotalSeats > 0)
                .OrderByDescending(e => (decimal)(e.TotalSeats - e.AvailableSeats) / e.TotalSeats)
                .ThenBy(e => e.StartAt)
                .ThenBy(e => e.Id)
                .Take(10)
                .ToListAsync(ct);
        }

        public async Task<(IReadOnlyList<Event> Items, int TotalCount)> GetEventsAsync(
            string? title, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct)
        {
            var query = dbContext.Events.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(title))
            {
                var loweredTitle = title.ToLower();
                query = query.Where(e => e.Title.ToLower().Contains(loweredTitle));
            }
            if (from.HasValue)
            {
                query = query.Where(e => e.StartAt >= from.Value);
            }
            if (to.HasValue)
            {
                query = query.Where(e => e.EndAt <= to.Value);
            }

            var totalCount = await query.CountAsync(ct);

            var items = await query
                .OrderBy(e => e.StartAt)
                .ThenBy(e => e.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

            return (items, totalCount);
        }

        public async Task<Event?> UpdateEventAsync(Event eventEntity, CancellationToken ct)
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
            var existingEvent = await GetForUpdateAsync(eventEntity.Id, ct);
            if (existingEvent is null)
            {
                return null;
            }

            existingEvent.UpdateDetails(eventEntity);
            await dbContext.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return existingEvent;
        }

        private async Task<Event?> GetForUpdateAsync(Guid eventId, CancellationToken ct)
        {
            var rows = await dbContext.Events
                .FromSql($"SELECT events.*, xmin FROM events WHERE id = {eventId} FOR UPDATE")
                .ToListAsync(ct);
            return rows.SingleOrDefault();
        }
    }
}
