namespace BookingsService.Infrastructure.Messaging;

public sealed class KafkaProducerOptions
{
    public string BootstrapServers { get; set; } = string.Empty;
}
