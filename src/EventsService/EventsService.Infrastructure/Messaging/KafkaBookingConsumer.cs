using Confluent.Kafka;
using EventsService.Application.Interfaces.Events;
using EventsService.Contracts;
using EventsService.Domain.SystemExceptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace EventsService.Infrastructure.Messaging;

public sealed class KafkaBookingConsumer(
    IOptions<KafkaConsumerOptions> options,
    BookingTopicInitializer topics,
    IServiceScopeFactory scopes,
    ILogger<KafkaBookingConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await topics.TryEnsureTopicsAsync(stoppingToken))
                    await ConsumeAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Kafka booking consumer interrupted. Will resume from the last committed offset");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = options.Value.BootstrapServers,
            GroupId = options.Value.ConsumerGroup,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            AllowAutoCreateTopics = false,
            EnableAutoCommit = false
        }).Build();

        try
        {
            consumer.Subscribe([BookingTopics.BookingConfirmed, BookingTopics.BookingCancelled]);
            while (!ct.IsCancellationRequested)
            {
                var record = consumer.Consume(ct);
                await HandleAsync(record, ct);
                // Commit only after the database change or an intentional skip.
                consumer.Commit(record);
            }
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task HandleAsync(ConsumeResult<string, string> record, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var events = scope.ServiceProvider.GetRequiredService<IEventService>();

            if (record.Topic == BookingTopics.BookingConfirmed)
            {
                var booking = Read<BookingConfirmed>(record);
                if (booking.BookingId == Guid.Empty || booking.EventId == Guid.Empty || booking.UserId == Guid.Empty ||
                    booking.SeatCount <= 0 || booking.ConfirmedAt == default)
                {
                    throw new JsonException("Booking confirmation requires valid IDs, a positive seat count and a confirmation time.");
                }

                if (!await events.ReserveSeatsAsync(booking, ct))
                    logger.LogDebug("Ignored confirmation for cancelled booking {BookingId}", booking.BookingId);
            }
            else if (record.Topic == BookingTopics.BookingCancelled)
            {
                var booking = Read<BookingCancelled>(record);
                if (booking.BookingId == Guid.Empty || booking.EventId == Guid.Empty)
                    throw new JsonException("Booking cancellation requires valid booking and event IDs.");

                if (!await events.ReleaseSeatsAsync(booking, ct))
                    logger.LogWarning("Ignored cancellation for booking {BookingId} because event {EventId} was not found", booking.BookingId, booking.EventId);
            }
        }
        catch (Exception ex) when (ex is JsonException or NotFoundException or NoAvailableSeatsException or EventAlreadyStartedException)
        {
            logger.LogWarning("Skipped booking notification at {Offset}. {Reason}", record.TopicPartitionOffset, ex.Message);
        }
    }

    private static T Read<T>(ConsumeResult<string, string> record) where T : class =>
        string.IsNullOrWhiteSpace(record.Message?.Value)
            ? throw new JsonException("A booking notification must contain JSON.")
            : JsonSerializer.Deserialize<T>(record.Message.Value) ?? throw new JsonException("A booking notification cannot be null.");
}
