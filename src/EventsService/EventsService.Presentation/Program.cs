using EventsService.Application.Caching;
using EventsService.Application.Interfaces.Caching;
using EventsService.Application.Interfaces.Events;
using EventsService.Application.Services;
using EventsService.Infrastructure.Caching;
using EventsService.Infrastructure.DataAccess;
using EventsService.Infrastructure.Messaging;
using EventsService.Infrastructure.Repositories;
using EventsService.Presentation.Exceptions;
using EventsService.Presentation.OpenApi;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using StackExchange.Redis;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    options.OperationFilter<BearerSecurityOperationFilter>();
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

builder.Services.AddDbContext<EventsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Database")));
var redisConfiguration = builder.Configuration.GetRequiredSection("Redis");
var redisConnectionString = redisConfiguration["ConnectionString"];
if (string.IsNullOrWhiteSpace(redisConnectionString))
    throw new InvalidOperationException("Redis:ConnectionString is required.");

var cacheOptions = redisConfiguration.Get<EventCacheOptions>();
if (cacheOptions is null || cacheOptions.EventTtl <= TimeSpan.Zero || cacheOptions.TopEventsTtl <= TimeSpan.Zero)
    throw new InvalidOperationException("Redis:EventTtl and Redis:TopEventsTtl must be positive time spans.");

builder.Services.AddSingleton(cacheOptions);
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
{
    var options = ConfigurationOptions.Parse(redisConnectionString);
    options.AbortOnConnectFail = false;
    options.BacklogPolicy = BacklogPolicy.FailFast;
    return ConnectionMultiplexer.Connect(options);
});
builder.Services.AddSingleton<ICacheService, RedisCacheService>();
builder.Services.AddScoped<IEventRepository, EventRepository>();
builder.Services.AddScoped<IEventService, EventService>();
builder.Services.AddOptions<KafkaConsumerOptions>()
    .BindConfiguration("Kafka")
    .Validate(options => !string.IsNullOrWhiteSpace(options.BootstrapServers), "Kafka:BootstrapServers is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ConsumerGroup), "Kafka:ConsumerGroup is required.")
    .ValidateOnStart();
builder.Services.AddSingleton<BookingTopicInitializer>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<BookingTopicInitializer>());
builder.Services.AddHostedService<KafkaBookingConsumer>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidateAudience = true,
        ValidAudience = builder.Configuration["Jwt:Audience"],
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Secret"]!)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        NameClaimType = JwtRegisteredClaimNames.UniqueName,
        RoleClaimType = "role"
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = context =>
        {
            if (!Guid.TryParse(context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId) || userId == Guid.Empty)
                context.Fail("Invalid user identifier.");

            return Task.CompletedTask;
        }
    };
});
builder.Services.AddAuthorization();

var app = builder.Build();
if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Database")))
    throw new InvalidOperationException(
        $"ConnectionStrings:Database is required. The current environment is {app.Environment.EnvironmentName}. " +
        "For local development, set the connection string in this project's User Secrets and use its launch profile.");
if (Encoding.UTF8.GetByteCount(app.Configuration["Jwt:Secret"] ?? string.Empty) < 32 ||
    string.IsNullOrWhiteSpace(app.Configuration["Jwt:Issuer"]) ||
    string.IsNullOrWhiteSpace(app.Configuration["Jwt:Audience"]))
{
    throw new InvalidOperationException("Jwt issuer, audience and a secret of at least 32 UTF-8 bytes are required.");
}

using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<EventsDbContext>().Database.MigrateAsync();

app.UseExceptionHandler();
app.UseStatusCodePages(context =>
{
    var httpContext = context.HttpContext;
    return Results.Problem(statusCode: httpContext.Response.StatusCode).ExecuteAsync(httpContext);
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health");
app.Run();

public partial class Program { }
