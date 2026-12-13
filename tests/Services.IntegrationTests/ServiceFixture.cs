using BookingsService.Presentation.Controllers;
using EventsService.Presentation.Controllers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Security.Cryptography;
using Testcontainers.PostgreSql;
using UsersService.Presentation.Controllers;

namespace Services.IntegrationTests;

public sealed class ServiceFixture : IAsyncLifetime
{
    private static readonly string[] ServiceNames = ["users", "events", "bookings"];
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private readonly string _jwtSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private PostgreSqlContainer? _container;
    private string? _adminConnection;
    private ServiceFactory<AuthController>? _users;
    private ServiceFactory<EventsController>? _events;
    private ServiceFactory<BookingsController>? _bookings;

    public volatile bool EventsInternalApiUnavailable;
    public string InternalKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string UsersConnection => ConnectionFor("users");
    public string EventsConnection => ConnectionFor("events");
    public string BookingsConnection => ConnectionFor("bookings");

    public async Task InitializeAsync()
    {
        var connection = Environment.GetEnvironmentVariable("EVENTS_SERVICE_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection))
        {
            _container = new PostgreSqlBuilder("postgres:16-alpine").Build();
            await _container.StartAsync();
            connection = _container.GetConnectionString();
        }

        _adminConnection = new NpgsqlConnectionStringBuilder(connection) { Database = "postgres" }.ConnectionString;

        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await admin.OpenAsync();
            foreach (var service in ServiceNames)
            {
                await using var command = admin.CreateCommand();
                command.CommandText = $"CREATE DATABASE {DatabaseFor(service)}";
                await command.ExecuteNonQueryAsync();
            }
        }

        _users = CreateFactory<AuthController>(UsersConnection);
        _events = CreateFactory<EventsController>(EventsConnection, new EventsOutage(this));
        using var users = Users();
        using var events = Events();
        var bookingsSettings = SettingsFor(BookingsConnection);
        bookingsSettings["Services:Users"] = users.BaseAddress!.AbsoluteUri;
        bookingsSettings["Services:Events"] = events.BaseAddress!.AbsoluteUri;
        _bookings = new ServiceFactory<BookingsController>(bookingsSettings);
        _bookings.UseKestrel(0);
        using var bookings = Bookings();
    }

    public HttpClient Users() => _users!.CreateClient();
    public HttpClient Events() => _events!.CreateClient();
    public HttpClient Bookings() => _bookings!.CreateClient();

    public async Task DisposeAsync()
    {
        if (_bookings is not null)
            await _bookings.DisposeAsync();
        if (_events is not null)
            await _events.DisposeAsync();
        if (_users is not null)
            await _users.DisposeAsync();

        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        if (_adminConnection is null)
            return;

        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.OpenAsync();
        foreach (var service in ServiceNames)
        {
            await using var command = admin.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS {DatabaseFor(service)} WITH (FORCE)";
            await command.ExecuteNonQueryAsync();
        }
    }

    private ServiceFactory<TEntryPoint> CreateFactory<TEntryPoint>(string connection, IStartupFilter? filter = null) where TEntryPoint : class
    {
        var factory = new ServiceFactory<TEntryPoint>(SettingsFor(connection), filter);
        factory.UseKestrel(0);
        return factory;
    }

    private Dictionary<string, string?> SettingsFor(string connection) => new()
    {
        ["ConnectionStrings:Database"] = connection,
        ["Jwt:Secret"] = _jwtSecret,
        ["Jwt:Issuer"] = "integration-tests",
        ["Jwt:Audience"] = "integration-tests",
        ["Jwt:LifetimeMinutes"] = "10",
        ["InternalApi:Key"] = InternalKey
    };

    private string DatabaseFor(string service) => $"split_{service}_{_suffix}";

    private string ConnectionFor(string service) =>
        new NpgsqlConnectionStringBuilder(_adminConnection) { Database = DatabaseFor(service), Pooling = false }.ConnectionString;

    private sealed class ServiceFactory<TEntryPoint>(Dictionary<string, string?> settings, IStartupFilter? filter = null)
        : WebApplicationFactory<TEntryPoint> where TEntryPoint : class
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings));
            if (filter is not null)
                builder.ConfigureServices(services => services.AddSingleton(filter));
        }
    }

    private sealed class EventsOutage(ServiceFixture fixture) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, continueRequest) =>
            {
                if (fixture.EventsInternalApiUnavailable && context.Request.Path.StartsWithSegments("/internal"))
                {
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    return;
                }

                await continueRequest(context);
            });
            next(app);
        };
    }
}
