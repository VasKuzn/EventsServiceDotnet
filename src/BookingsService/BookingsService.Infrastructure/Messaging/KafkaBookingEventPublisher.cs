using BookingsService.Application.Interfaces.Bookings;
using Confluent.Kafka;
using EventsService.Contracts;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace BookingsService.Infrastructure.Messaging;

public sealed class KafkaBookingEventPublisher : IBookingEventPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;

    public KafkaBookingEventPublisher(IOptions<KafkaProducerOptions> options)
    {
        _producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = options.Value.BootstrapServers,
            EnableIdempotence = true,
            AllowAutoCreateTopics = false,
            MessageTimeoutMs = 10_000
        }).Build();
    }

    public Task PublishAsync(BookingConfirmed notification, CancellationToken ct) =>
        PublishAsync(BookingTopics.BookingConfirmed, notification.EventId, notification, ct);

    public Task PublishAsync(BookingCancelled notification, CancellationToken ct) =>
        PublishAsync(BookingTopics.BookingCancelled, notification.EventId, notification, ct);

    private Task PublishAsync<T>(string topic, Guid eventId, T notification, CancellationToken ct) =>
        _producer.ProduceAsync(topic, new Message<string, string>
        {
            Key = eventId.ToString("D"),
            Value = JsonSerializer.Serialize(notification)
        }, ct);

    public void Dispose() => _producer.Dispose();
}
