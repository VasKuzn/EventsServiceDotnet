using System.Net.Http.Json;
using EventsService.Application.DataTransferObjects.Events;
using Npgsql;

namespace Services.IntegrationTests;

public sealed class TopEventsTests(ServiceFixture fixture) : IClassFixture<ServiceFixture>
{
    [Fact]
    public async Task TopEvents_ReturnsTenEventsOrderedBySoldShareWithStableTies()
    {
        var startAt = DateTime.UtcNow.AddDays(1);
        var highestShare = (Id: Guid.NewGuid(), StartAt: startAt, Total: 10, Available: 1);
        var earlierTie = (Id: Guid.NewGuid(), StartAt: startAt.AddHours(-1), Total: 4, Available: 1);
        var laterTies = new[]
        {
            (Id: Guid.NewGuid(), StartAt: startAt, Total: 100, Available: 25),
            (Id: Guid.NewGuid(), StartAt: startAt, Total: 8, Available: 2)
        }.OrderBy(item => item.Id);
        var lowerShares = Enumerable.Range(1, 6)
            .Select(hour => (Id: Guid.NewGuid(), StartAt: startAt.AddHours(hour), Total: 4, Available: 3))
            .ToArray();
        var unsold = (Id: Guid.NewGuid(), StartAt: startAt, Total: 4, Available: 4);
        var expected = new[] { highestShare, earlierTie }.Concat(laterTies).Concat(lowerShares).ToArray();

        await using var connection = new NpgsqlConnection(fixture.EventsConnection);
        await connection.OpenAsync();
        await using var batch = new NpgsqlBatch(connection);
        foreach (var item in expected.Reverse().Prepend(unsold))
        {
            var command = new NpgsqlBatchCommand(
                """
                INSERT INTO events (id, title, start_at, end_at, total_seats, available_seats)
                VALUES ($1, 'Ranking test', $2, $3, $4, $5)
                """);
            command.Parameters.Add(new NpgsqlParameter { Value = item.Id });
            command.Parameters.Add(new NpgsqlParameter { Value = item.StartAt });
            command.Parameters.Add(new NpgsqlParameter { Value = item.StartAt.AddHours(1) });
            command.Parameters.Add(new NpgsqlParameter { Value = item.Total });
            command.Parameters.Add(new NpgsqlParameter { Value = item.Available });
            batch.BatchCommands.Add(command);
        }
        await batch.ExecuteNonQueryAsync();

        using var events = fixture.Events();
        var result = await events.GetFromJsonAsync<EventResponseDto[]>("/events/top");

        Assert.NotNull(result);
        Assert.Equal(expected.Select(item => item.Id), result.Select(item => item.Id));
    }
}
