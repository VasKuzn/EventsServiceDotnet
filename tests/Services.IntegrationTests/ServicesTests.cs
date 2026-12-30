using Confluent.Kafka;
using EventsService.Contracts;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace Services.IntegrationTests;

public sealed class ServicesTests(ServiceFixture fixture) : IClassFixture<ServiceFixture>
{
    [Fact]
    public async Task BookingLifecycle_UsesThreeDatabases_AndReturnsSeatOnce()
    {
        var adminToken = await RegisterAsync("Admin");
        var ownerToken = await RegisterAsync();
        var otherToken = await RegisterAsync();
        using var events = Authorize(fixture.Events(), adminToken);
        using var bookings = Authorize(fixture.Bookings(), ownerToken);
        using var stranger = Authorize(fixture.Bookings(), otherToken);
        using var admin = Authorize(fixture.Bookings(), adminToken);
        var eventId = await CreateEventAsync(events, 1);
        var bookPath = $"/events/{eventId}/book";

        using var created = await bookings.PostAsync(bookPath, null);
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        var bookingPath = created.Headers.Location!.AbsolutePath;
        var booking = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Pending", booking.GetProperty("status").GetString());
        await WaitForStatusAsync(bookings, bookingPath, "Confirmed");
        await WaitForSeatsAsync(events, eventId, 0);
        Assert.Equal(eventId.ToString("D"), ReadConfirmation(booking.GetProperty("id").GetGuid()).Message.Key);

        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(bookingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.DeleteAsync(bookingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(bookingPath)).StatusCode);

        var cancellations = await Task.WhenAll(bookings.DeleteAsync(bookingPath), admin.DeleteAsync(bookingPath));
        Assert.All(cancellations, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        await WaitForStatusAsync(bookings, bookingPath, "Cancelled");
        await WaitForSeatsAsync(events, eventId, 1);

        Assert.Equal(new[] { "users" }, await TablesAsync(fixture.UsersConnection));
        Assert.Equal(new[] { "events", "seat_reservations" }, await TablesAsync(fixture.EventsConnection));
        Assert.Equal(new[] { "booking_outbox", "bookings" }, await TablesAsync(fixture.BookingsConnection));
    }

    [Fact]
    public async Task Bookings_AcceptsIssuedJwtUntilExpiryIndependentlyOfUsersDatabase()
    {
        var adminToken = await RegisterAsync("Admin");
        var deletedLogin = $"deleted-{Guid.NewGuid():N}";
        var staleToken = await RegisterAsync(login: deletedLogin);
        using var events = Authorize(fixture.Events(), adminToken);
        var eventId = await CreateEventAsync(events, 1);
        using var deleted = Authorize(fixture.Bookings(), staleToken);

        await using (var users = new NpgsqlConnection(fixture.UsersConnection))
        {
            await users.OpenAsync();
            await using var command = new NpgsqlCommand("DELETE FROM users WHERE login = $1", users);
            command.Parameters.Add(new NpgsqlParameter { Value = deletedLogin });
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        using var response = await deleted.PostAsync($"/events/{eventId}/book", null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await WaitForStatusAsync(deleted, response.Headers.Location!.AbsolutePath, "Confirmed");
        await WaitForSeatsAsync(events, eventId, 0);
    }

    [Fact]
    public async Task ConcurrentBookings_OnlyKafkaConsumerSpendsAvailableSeats()
    {
        var adminToken = await RegisterAsync("Admin");
        var ownerToken = await RegisterAsync();
        using var events = Authorize(fixture.Events(), adminToken);
        var eventId = await CreateEventAsync(events, 2);
        var path = $"/events/{eventId}/book";
        using var owner = Authorize(fixture.Bookings(), ownerToken);
        using var admin = Authorize(fixture.Bookings(), adminToken);
        Assert.Equal(2, await AvailableSeatsAsync(events, eventId));

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(index => (index % 2 == 0 ? owner : admin).PostAsync(path, null)));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Accepted, response.StatusCode));
        await WaitForSeatsAsync(events, eventId, 0);
        foreach (var response in responses)
            await WaitForStatusAsync(admin, response.Headers.Location!.AbsolutePath, "Confirmed");
        Assert.Equal(0, await AvailableSeatsAsync(events, eventId));
    }

    [Fact]
    public async Task JwtBearer_RequiresAuthenticationForBookingsAndAdminForEventWrites()
    {
        using var bookings = fixture.Bookings();
        bookings.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        var eventId = Guid.NewGuid();
        using var anonymousBooking = await bookings.PostAsync($"/events/{eventId}/book", null);
        await AssertProblemDetailsAsync(anonymousBooking, HttpStatusCode.Unauthorized);
        Assert.Contains(anonymousBooking.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");

        using var events = Authorize(fixture.Events(), await RegisterAsync());
        events.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        using var create = await events.PostAsync("/events", null);
        using var update = await events.PutAsync($"/events/{eventId}", null);
        using var delete = await events.DeleteAsync($"/events/{eventId}");
        await AssertProblemDetailsAsync(create, HttpStatusCode.Forbidden);
        await AssertProblemDetailsAsync(update, HttpStatusCode.Forbidden);
        await AssertProblemDetailsAsync(delete, HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("signature")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expiry")]
    [InlineData("subject")]
    public async Task JwtBearer_RejectsInvalidTokenInBothProtectedApis(string invalidClaim)
    {
        var now = DateTime.UtcNow;
        var key = invalidClaim == "signature" ? fixture.JwtSecret + "-different" : fixture.JwtSecret;
        var token = new JwtSecurityToken(
            issuer: invalidClaim == "issuer" ? "wrong-issuer" : ServiceFixture.JwtIssuer,
            audience: invalidClaim == "audience" ? "wrong-audience" : ServiceFixture.JwtAudience,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, invalidClaim == "subject" ? "invalid-id" : Guid.NewGuid().ToString()),
                new Claim("role", "Admin")
            ],
            notBefore: now.AddHours(-1),
            expires: invalidClaim == "expiry" ? now.AddMinutes(-1) : now.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        var jwt = new JwtSecurityTokenHandler().WriteToken(token);

        using var events = Authorize(fixture.Events(), jwt);
        using var bookings = Authorize(fixture.Bookings(), jwt);
        using var create = await events.PostAsync("/events", null);
        using var book = await bookings.PostAsync($"/events/{Guid.NewGuid()}/book", null);
        Assert.Equal(HttpStatusCode.Unauthorized, create.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, book.StatusCode);
    }

    [Fact]
    public async Task Consumer_SkipsMalformedMissingAndSoldOutMessages_AndAppliesEachBookingOnce()
    {
        using var events = Authorize(fixture.Events(), await RegisterAsync("Admin"));
        var eventId = await CreateEventAsync(events, 4);
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = fixture.KafkaBootstrapServers,
            MessageTimeoutMs = 10_000
        }).Build();
        var firstBooking = new BookingConfirmed(Guid.NewGuid(), eventId, Guid.NewGuid(), 2, DateTimeOffset.UtcNow);
        var secondBooking = firstBooking with { BookingId = Guid.NewGuid(), SeatCount = 1 };
        var cancelledBeforeConfirmation = secondBooking with { BookingId = Guid.NewGuid() };

        await producer.ProduceAsync(BookingTopics.BookingConfirmed, new Message<string, string>
        {
            Key = eventId.ToString("D"),
            Value = "{ malformed"
        });
        await ConfirmAsync(firstBooking with { BookingId = Guid.NewGuid(), EventId = Guid.NewGuid() });
        await ConfirmAsync(firstBooking with { BookingId = Guid.NewGuid(), SeatCount = 5 });
        await ConfirmAsync(firstBooking);
        await ConfirmAsync(firstBooking);
        await ConfirmAsync(secondBooking);
        await WaitForSeatsAsync(events, eventId, 1);

        await CancelAsync(firstBooking);
        await CancelAsync(firstBooking);
        await CancelAsync(cancelledBeforeConfirmation);
        await WaitForSeatsAsync(events, eventId, 3);
        await WaitUntilAsync(ct => CancellationRecordedAsync(cancelledBeforeConfirmation.BookingId, ct));

        await ConfirmAsync(cancelledBeforeConfirmation);
        await ConfirmAsync(secondBooking with { BookingId = Guid.NewGuid() });
        await WaitForSeatsAsync(events, eventId, 2);

        Task ConfirmAsync(BookingConfirmed notification) => producer.ProduceAsync(BookingTopics.BookingConfirmed,
            new Message<string, string> { Key = eventId.ToString("D"), Value = JsonSerializer.Serialize(notification) });

        Task CancelAsync(BookingConfirmed notification) => producer.ProduceAsync(BookingTopics.BookingCancelled,
            new Message<string, string>
            {
                Key = eventId.ToString("D"),
                Value = JsonSerializer.Serialize(new BookingCancelled(notification.BookingId, notification.EventId))
            });
    }

    [Fact]
    public async Task ConcurrentBookings_RespectUserQuota_AndOwnerCanCancelAfterEventDeletion()
    {
        using var events = Authorize(fixture.Events(), await RegisterAsync("Admin"));
        using var bookings = Authorize(fixture.Bookings(), await RegisterAsync());
        var eventId = await CreateEventAsync(events, 12);

        var responses = await Task.WhenAll(Enumerable.Range(0, 11)
            .Select(_ => bookings.PostAsync($"/events/{eventId}/book", null)));
        Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.Accepted));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        await WaitForSeatsAsync(events, eventId, 2);

        var bookingPath = responses.First(response => response.IsSuccessStatusCode).Headers.Location!.AbsolutePath;
        using var deletion = await events.DeleteAsync($"/events/{eventId}");
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        using var deletedEvent = await events.GetAsync($"/events/{eventId}");
        Assert.Equal(HttpStatusCode.NotFound, deletedEvent.StatusCode);
        using var obsoleteBooking = await bookings.GetAsync(bookingPath);
        Assert.Equal(HttpStatusCode.OK, obsoleteBooking.StatusCode);
        using var cancelled = await bookings.DeleteAsync(bookingPath);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        var newEvent = await CreateEventAsync(events, 1);
        using var accepted = await bookings.PostAsync($"/events/{newEvent}/book", null);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
    }

    [Fact]
    public async Task Outbox_PersistsStatusBeforePublishingAndRetriesDelivery()
    {
        using var events = Authorize(fixture.Events(), await RegisterAsync("Admin"));
        using var bookings = Authorize(fixture.Bookings(), await RegisterAsync());
        var eventId = await CreateEventAsync(events, 1);
        string bookingPath;
        Guid bookingId;

        try
        {
            fixture.PausePublishing = true;
            using var created = await bookings.PostAsync($"/events/{eventId}/book", null);
            Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
            bookingPath = created.Headers.Location!.AbsolutePath;
            bookingId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await WaitForStatusAsync(bookings, bookingPath, "Confirmed");
            Assert.True(await HasUnpublishedMessageAsync(bookingId, "Confirmed", CancellationToken.None));
            Assert.Equal(1, await AvailableSeatsAsync(events, eventId));
        }
        finally
        {
            fixture.PausePublishing = false;
        }

        await WaitForSeatsAsync(events, eventId, 0);

        try
        {
            fixture.PausePublishing = true;
            using var cancellation = await bookings.DeleteAsync(bookingPath);
            Assert.Equal(HttpStatusCode.NoContent, cancellation.StatusCode);
            await WaitForStatusAsync(bookings, bookingPath, "Cancelled");
            Assert.True(await HasUnpublishedMessageAsync(bookingId, "Cancelled", CancellationToken.None));
            Assert.Equal(0, await AvailableSeatsAsync(events, eventId));
        }
        finally
        {
            fixture.PausePublishing = false;
        }

        await WaitForSeatsAsync(events, eventId, 1);
        await WaitUntilAsync(async ct => !await HasUnpublishedMessageAsync(bookingId, "Cancelled", ct));
    }

    private async Task<string> RegisterAsync(string role = "User", string? login = null)
    {
        using var users = fixture.Users();
        login ??= $"user-{Guid.NewGuid():N}";
        const string password = "integration-test-password";
        using var registration = await users.PostAsJsonAsync("/auth/register", new { login, password, role });
        Assert.Equal(HttpStatusCode.NoContent, registration.StatusCode);
        using var response = await users.PostAsJsonAsync("/auth/login", new { login, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("token").GetString()!;
    }

    private static HttpClient Authorize(HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task AssertProblemDetailsAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)status, problem.GetProperty("status").GetInt32());
    }

    private static async Task<Guid> CreateEventAsync(HttpClient client, int totalSeats)
    {
        var startAt = DateTimeOffset.UtcNow.AddDays(1);
        using var response = await client.PostAsJsonAsync("/events",
            new { title = "Integration test", startAt, endAt = startAt.AddHours(1), totalSeats });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<int> AvailableSeatsAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonElement>($"/events/{id}")).GetProperty("availableSeats").GetInt32();

    private static Task WaitForSeatsAsync(HttpClient client, Guid id, int expected) =>
        WaitUntilAsync(async ct =>
        {
            var snapshot = await client.GetFromJsonAsync<JsonElement>($"/events/{id}", ct);
            return snapshot.GetProperty("availableSeats").GetInt32() == expected;
        });

    private ConsumeResult<string, string> ReadConfirmation(Guid bookingId)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = fixture.KafkaBootstrapServers,
            GroupId = $"test-key-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }).Build();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        consumer.Subscribe(BookingTopics.BookingConfirmed);
        try
        {
            while (true)
            {
                var record = consumer.Consume(deadline.Token);
                try
                {
                    if (JsonSerializer.Deserialize<BookingConfirmed>(record.Message.Value)?.BookingId == bookingId)
                        return record;
                }
                catch (JsonException)
                {
                    // This test group can also read malformed messages from other tests.
                }
            }
        }
        finally
        {
            consumer.Close();
        }
    }

    private Task<bool> CancellationRecordedAsync(Guid bookingId, CancellationToken ct) =>
        HasRowAsync(fixture.EventsConnection,
            "SELECT EXISTS (SELECT 1 FROM seat_reservations WHERE booking_id = $1 AND is_released)",
            [bookingId], ct);

    private Task<bool> HasUnpublishedMessageAsync(Guid bookingId, string status, CancellationToken ct) =>
        HasRowAsync(fixture.BookingsConnection,
            "SELECT EXISTS (SELECT 1 FROM booking_outbox WHERE booking_id = $1 AND status = $2)",
            [bookingId, status], ct);

    private static async Task<bool> HasRowAsync(string database, string sql, object[] parameters, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in parameters)
            command.Parameters.Add(new NpgsqlParameter { Value = value });

        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private static Task WaitForStatusAsync(HttpClient client, string path, string expected) =>
        WaitUntilAsync(async ct =>
        {
            var booking = await client.GetFromJsonAsync<JsonElement>(path, ct);
            return booking.GetProperty("status").GetString() == expected;
        });

    private static async Task WaitUntilAsync(Func<CancellationToken, Task<bool>> condition)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await condition(deadline.Token))
            await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
    }

    private static async Task<string[]> TablesAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT tablename FROM pg_tables WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory' ORDER BY tablename", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await reader.ReadAsync())
            tables.Add(reader.GetString(0));
        return tables.ToArray();
    }
}

