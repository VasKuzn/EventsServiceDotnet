using BookingsService.Application.Interfaces.Bookings;
using BookingsService.Application.Services;
using BookingsService.Infrastructure.BackgroundServices;
using BookingsService.Infrastructure.DataAccess;
using BookingsService.Infrastructure.Messaging;
using BookingsService.Infrastructure.Repositories;
using BookingsService.Presentation.Configuration;
using BookingsService.Presentation.Exceptions;
using BookingsService.Presentation.OpenApi;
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

builder.Services.AddDbContext<BookingsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Database")));
builder.Services.AddScoped<IBookingRepository, BookingRepository>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<IBookingService>(provider => provider.GetRequiredService<BookingService>());
builder.Services.AddUsersClient(builder.Configuration);
builder.Services.AddOptions<KafkaProducerOptions>()
    .BindConfiguration("Kafka")
    .Validate(options => !string.IsNullOrWhiteSpace(options.BootstrapServers), "Kafka:BootstrapServers is required.")
    .ValidateOnStart();
builder.Services.AddSingleton<IBookingEventPublisher, KafkaBookingEventPublisher>();
builder.Services.AddHostedService<BookingProcessingBackgroundService>();
builder.Services.AddHostedService<BookingOutboxBackgroundService>();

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
_ = ServiceClients.ReadUsersAddress(app.Configuration);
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
    await scope.ServiceProvider.GetRequiredService<BookingsDbContext>().Database.MigrateAsync();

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
app.Run();

public partial class Program { }
