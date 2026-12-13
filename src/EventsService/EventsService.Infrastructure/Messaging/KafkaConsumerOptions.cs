namespace EventsService.Infrastructure.Messaging;

public sealed class KafkaConsumerOptions
{
    public string BootstrapServers { get; set; } = string.Empty;
    public string ConsumerGroup { get; set; } = string.Empty;
}
