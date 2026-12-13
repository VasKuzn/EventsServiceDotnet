using Confluent.Kafka;
using Confluent.Kafka.Admin;
using EventsService.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventsService.Infrastructure.Messaging;

public sealed class BookingTopicInitializer(
    IOptions<KafkaConsumerOptions> options, ILogger<BookingTopicInitializer> logger) : IHostedService
{
    private bool _topicsReady;

    public async Task StartAsync(CancellationToken ct) => await TryEnsureTopicsAsync(ct);

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    public async Task<bool> TryEnsureTopicsAsync(CancellationToken ct)
    {
        if (_topicsReady)
            return true;

        try
        {
            using var admin = new AdminClientBuilder(new AdminClientConfig
            {
                BootstrapServers = options.Value.BootstrapServers
            }).Build();

            await admin.CreateTopicsAsync(
                [
                    new TopicSpecification { Name = BookingTopics.BookingConfirmed, NumPartitions = 3, ReplicationFactor = -1 },
                    new TopicSpecification { Name = BookingTopics.BookingCancelled, NumPartitions = 3, ReplicationFactor = -1 }
                ],
                new CreateTopicsOptions
                {
                    RequestTimeout = TimeSpan.FromSeconds(4),
                    OperationTimeout = TimeSpan.FromSeconds(3)
                }).WaitAsync(ct);
        }
        catch (CreateTopicsException ex) when (ex.Results.All(result =>
            result.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists))
        {
            // Kafka reports an existing topic as a result even when the other topic was created.
        }
        catch (KafkaException ex)
        {
            logger.LogWarning(ex, "Could not ensure Kafka booking topics exist. Will retry");
            return false;
        }

        _topicsReady = true;
        return true;
    }
}
