using EventsService.Application.Interfaces.Events;
using EventsService.Application.Services;
using EventsService.Infrastructure.DataAccess;
using EventsService.Infrastructure.Repositories;
using EventsService.Presentation.Security;
using EventsService.Presentation.Exceptions;
using EventsService.Presentation.OpenApi;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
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

builder.Services.AddDbContext<EventsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Database")));
builder.Services.AddScoped<IEventRepository, EventRepository>();
builder.Services.AddScoped<IEventService, EventService>();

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
if (Encoding.UTF8.GetByteCount(app.Configuration["InternalApi:Key"] ?? string.Empty) < 32)
    throw new InvalidOperationException("InternalApi:Key must contain at least 32 UTF-8 bytes.");
if (Encoding.UTF8.GetByteCount(app.Configuration["Jwt:Secret"] ?? string.Empty) < 32 ||
    string.IsNullOrWhiteSpace(app.Configuration["Jwt:Issuer"]) ||
    string.IsNullOrWhiteSpace(app.Configuration["Jwt:Audience"]))
{
    throw new InvalidOperationException("Jwt issuer, audience and a secret of at least 32 UTF-8 bytes are required.");
}

using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<EventsDbContext>().Database.MigrateAsync();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
var reservations = app.MapGroup("/internal/events/{eventId:guid}")
    .ExcludeFromDescription()
    .AddEndpointFilter<InternalRequestFilter>();
reservations.MapGet("", async (Guid eventId, IEventService events, CancellationToken ct) =>
{
    await events.GetEventAsync(eventId, ct);
    return Results.NoContent();
});
reservations.MapPut("/reservations/{bookingId:guid}", async (Guid eventId, Guid bookingId, IEventService events, CancellationToken ct) =>
    await events.ReserveSeatAsync(eventId, bookingId, ct) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status410Gone));
reservations.MapDelete("/reservations/{bookingId:guid}", async (Guid eventId, Guid bookingId, IEventService events, CancellationToken ct) =>
{
    await events.ReleaseSeatAsync(eventId, bookingId, ct);
    return Results.NoContent();
});
app.Run();

public partial class Program { }
