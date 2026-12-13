using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Domain.Enums;
using BookingsService.Infrastructure.DataAccess;
using EventsService.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BookingsService.Infrastructure.BackgroundServices;

public sealed class BookingOutboxBackgroundService(
    IServiceScopeFactory scopes,
    IBookingEventPublisher publisher,
    ILogger<BookingOutboxBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await PublishNextAsync(stoppingToken))
                    continue;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not publish the next booking notification. Will retry");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    private async Task<bool> PublishNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BookingsDbContext>();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        // Every dispatcher starts at the head of the queue, so replicas cannot skip an earlier locked row.
        var rows = await dbContext.BookingOutbox
            .FromSqlRaw("SELECT * FROM booking_outbox ORDER BY id LIMIT 1 FOR UPDATE")
            .ToListAsync(ct);
        if (rows.Count == 0)
            return false;

        var message = rows[0];
        switch (message.Status)
        {
            case BookingStatus.Confirmed:
                await publisher.PublishAsync(
                    new BookingConfirmed(message.BookingId, message.EventId, message.UserId, 1, new DateTimeOffset(message.OccurredAt)),
                    ct);
                break;
            case BookingStatus.Cancelled:
                await publisher.PublishAsync(new BookingCancelled(message.BookingId, message.EventId), ct);
                break;
            default:
                throw new InvalidOperationException($"Unexpected booking outbox status {message.Status}.");
        }

        dbContext.BookingOutbox.Remove(message);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
