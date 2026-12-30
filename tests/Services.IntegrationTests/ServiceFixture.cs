using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Infrastructure.Messaging;
using BookingsService.Presentation.Controllers;
using EventsService.Contracts;
using EventsService.Presentation.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Security.Cryptography;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using UsersService.Presentation.Controllers;

namespace Services.IntegrationTests;

public sealed class ServiceFixture : IAsyncLifetime
{
    private static readonly string[] ServiceNames = ["users", "events", "bookings"];
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    public const string JwtIssuer = "integration-tests";
    public const string JwtAudience = "integration-api";
    private PostgreSqlContainer? _container;
    private KafkaContainer? _kafka;
    private string? _adminConnection;
    private ServiceFactory<AuthController>? _users;
    private ServiceFactory<EventsController>? _events;
    private ServiceFactory<BookingsController>? _bookings;

    public volatile bool PausePublishing;
    public string KafkaBootstrapServers { get; private set; } = null!;
    public string JwtSecret { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string UsersConnection => ConnectionFor("users");
    public string EventsConnection => ConnectionFor("events");
    public string BookingsConnection => ConnectionFor("bookings");

    public async Task InitializeAsync()
    {
        var brokers = Environment.GetEnvironmentVariable("EVENTS_SERVICE_TEST_KAFKA");
        if (string.IsNullOrWhiteSpace(brokers))
        {
            _kafka = new KafkaBuilder("confluentinc/cp-kafka:7.9.4").WithKRaft().Build();
            await _kafka.StartAsync();
            brokers = _kafka.GetBootstrapAddress();
        }

        KafkaBootstrapServers = brokers;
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
        _events = CreateFactory<EventsController>(EventsConnection);
        using var users = Users();
        using var events = Events();
        _bookings = new ServiceFactory<BookingsController>(SettingsFor(BookingsConnection), services =>
        {
            services.AddSingleton<KafkaBookingEventPublisher>();
            services.AddSingleton<IBookingEventPublisher>(provider =>
                new ControlledPublisher(this, provider.GetRequiredService<KafkaBookingEventPublisher>()));
        });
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
        if (_kafka is not null)
            await _kafka.DisposeAsync();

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

    private ServiceFactory<TEntryPoint> CreateFactory<TEntryPoint>(string connection) where TEntryPoint : class
    {
        var factory = new ServiceFactory<TEntryPoint>(SettingsFor(connection));
        factory.UseKestrel(0);
        return factory;
    }

    private Dictionary<string, string?> SettingsFor(string connection) => new()
    {
        ["ConnectionStrings:Database"] = connection,
        ["ConnectionStrings:Redis"] = Environment.GetEnvironmentVariable("EVENTS_SERVICE_TEST_REDIS")
            ?? "127.0.0.1:1,connectTimeout=1000,connectRetry=0,asyncTimeout=1000",
        ["Jwt:Secret"] = JwtSecret,
        ["Jwt:Issuer"] = JwtIssuer,
        ["Jwt:Audience"] = JwtAudience,
        ["Jwt:LifetimeMinutes"] = "10",
        ["Registration:AllowAdmin"] = "true",
        ["Kafka:BootstrapServers"] = KafkaBootstrapServers,
        ["Kafka:ConsumerGroup"] = "events-integration-" + _suffix
    };

    private string DatabaseFor(string service) => $"split_{service}_{_suffix}";

    private string ConnectionFor(string service) =>
        new NpgsqlConnectionStringBuilder(_adminConnection) { Database = DatabaseFor(service), Pooling = false }.ConnectionString;

    private sealed class ServiceFactory<TEntryPoint>(
        Dictionary<string, string?> settings, Action<IServiceCollection>? configureServices = null)
        : WebApplicationFactory<TEntryPoint> where TEntryPoint : class
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration(config => config.AddInMemoryCollection(settings));
            if (configureServices is not null)
                builder.ConfigureServices(configureServices);
        }
    }

    private sealed class ControlledPublisher(ServiceFixture fixture, KafkaBookingEventPublisher publisher) : IBookingEventPublisher
    {
        public Task PublishAsync(BookingConfirmed notification, CancellationToken ct) =>
            fixture.PausePublishing
                ? Task.FromException(new IOException("Simulated Kafka delivery failure."))
                : publisher.PublishAsync(notification, ct);

        public Task PublishAsync(BookingCancelled notification, CancellationToken ct) =>
            fixture.PausePublishing
                ? Task.FromException(new IOException("Simulated Kafka delivery failure."))
                : publisher.PublishAsync(notification, ct);
    }
}
