using Npgsql;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
        Assert.Equal(0, await AvailableSeatsAsync(events, eventId));
        await WaitForStatusAsync(bookings, bookingPath, "Confirmed");

        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync(bookingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.DeleteAsync(bookingPath)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(bookingPath)).StatusCode);

        var cancellations = await Task.WhenAll(bookings.DeleteAsync(bookingPath), admin.DeleteAsync(bookingPath));
        Assert.All(cancellations, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        Assert.Equal(1, await AvailableSeatsAsync(events, eventId));
        await WaitForStatusAsync(bookings, bookingPath, "Cancelled");

        Assert.Equal(new[] { "users" }, await TablesAsync(fixture.UsersConnection));
        Assert.Equal(new[] { "events", "seat_reservations" }, await TablesAsync(fixture.EventsConnection));
        Assert.Equal(new[] { "bookings" }, await TablesAsync(fixture.BookingsConnection));
    }

    [Fact]
    public async Task ConcurrentBookings_RespectCapacity_AndMissingOwnerReturnsUnauthorized()
    {
        var adminToken = await RegisterAsync("Admin");
        var ownerToken = await RegisterAsync();
        var deletedLogin = $"deleted-{Guid.NewGuid():N}";
        var staleToken = await RegisterAsync(login: deletedLogin);
        using var events = Authorize(fixture.Events(), adminToken);
        var eventId = await CreateEventAsync(events, 2);
        var path = $"/events/{eventId}/book";
        using var owner = Authorize(fixture.Bookings(), ownerToken);
        using var admin = Authorize(fixture.Bookings(), adminToken);
        using var deleted = Authorize(fixture.Bookings(), staleToken);

        await using (var users = new NpgsqlConnection(fixture.UsersConnection))
        {
            await users.OpenAsync();
            await using var command = new NpgsqlCommand("DELETE FROM users WHERE login = $1", users);
            command.Parameters.Add(new NpgsqlParameter { Value = deletedLogin });
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await deleted.PostAsync(path, null)).StatusCode);
        Assert.Equal(2, await AvailableSeatsAsync(events, eventId));

        var responses = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(index => (index % 2 == 0 ? owner : admin).PostAsync(path, null)));
        Assert.Equal(2, responses.Count(response => response.StatusCode == HttpStatusCode.Accepted));
        Assert.Equal(6, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(0, await AvailableSeatsAsync(events, eventId));
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync($"/events/{Guid.NewGuid()}/book", null)).StatusCode);
    }

    [Fact]
    public async Task InternalReservation_RequiresServiceKey_AndReleasePreventsLateReservation()
    {
        using var events = Authorize(fixture.Events(), await RegisterAsync("Admin"));
        var eventId = await CreateEventAsync(events, 1);
        var reservationPath = $"/internal/events/{eventId}/reservations/{Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await events.PutAsync(reservationPath, null)).StatusCode);

        events.DefaultRequestHeaders.Add("X-Internal-Key", fixture.InternalKey);
        Assert.Equal(HttpStatusCode.NoContent, (await events.DeleteAsync(reservationPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await events.PutAsync(reservationPath, null)).StatusCode);
        Assert.Equal(1, await AvailableSeatsAsync(events, eventId));
    }

    [Fact]
    public async Task ConcurrentBookings_RespectUserQuota_AndDeletedEventsFreeQuota()
    {
        using var events = Authorize(fixture.Events(), await RegisterAsync("Admin"));
        using var bookings = Authorize(fixture.Bookings(), await RegisterAsync());
        var eventId = await CreateEventAsync(events, 12);

        var responses = await Task.WhenAll(Enumerable.Range(0, 11)
            .Select(_ => bookings.PostAsync($"/events/{eventId}/book", null)));
        Assert.Equal(10, responses.Count(response => response.StatusCode == HttpStatusCode.Accepted));
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, await AvailableSeatsAsync(events, eventId));

        var bookingPath = responses.First(response => response.IsSuccessStatusCode).Headers.Location!.AbsolutePath;
        using var deletion = await events.DeleteAsync($"/events/{eventId}");
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        using var obsoleteBooking = await bookings.GetAsync(bookingPath);
        Assert.Equal(HttpStatusCode.NotFound, obsoleteBooking.StatusCode);
        var newEvent = await CreateEventAsync(events, 1);
        using var accepted = await bookings.PostAsync($"/events/{newEvent}/book", null);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
    }

    [Fact]
    public async Task BookingWorker_RetriesReservationsAndReleasesAfterEventsRecovers()
    {
        using var events = Authorize(fixture.Events(), await RegisterAsync("Admin"));
        using var bookings = Authorize(fixture.Bookings(), await RegisterAsync());
        var eventId = await CreateEventAsync(events, 1);
        string bookingPath;

        try
        {
            fixture.EventsInternalApiUnavailable = true;
            using var created = await bookings.PostAsync($"/events/{eventId}/book", null);
            Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
            bookingPath = created.Headers.Location!.AbsolutePath;
            Assert.Equal(1, await AvailableSeatsAsync(events, eventId));
        }
        finally
        {
            fixture.EventsInternalApiUnavailable = false;
        }

        await WaitForStatusAsync(bookings, bookingPath, "Confirmed");
        Assert.Equal(0, await AvailableSeatsAsync(events, eventId));

        try
        {
            fixture.EventsInternalApiUnavailable = true;
            using var cancellation = await bookings.DeleteAsync(bookingPath);
            Assert.Equal(HttpStatusCode.NoContent, cancellation.StatusCode);
            Assert.Equal(0, await AvailableSeatsAsync(events, eventId));
        }
        finally
        {
            fixture.EventsInternalApiUnavailable = false;
        }

        await WaitUntilAsync(async ct =>
        {
            var snapshot = await events.GetFromJsonAsync<JsonElement>($"/events/{eventId}", ct);
            return snapshot.GetProperty("availableSeats").GetInt32() == 1;
        });
        await WaitForStatusAsync(bookings, bookingPath, "Cancelled");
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

