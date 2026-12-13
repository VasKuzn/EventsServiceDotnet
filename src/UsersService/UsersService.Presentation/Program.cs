using Microsoft.EntityFrameworkCore;
using System.Text;
using System.Text.Json.Serialization;
using UsersService.Application.Interfaces.Auth;
using UsersService.Application.Services;
using UsersService.Infrastructure.DataAccess;
using UsersService.Infrastructure.Repositories;
using UsersService.Infrastructure.Security;
using UsersService.Presentation.Exceptions;
using UsersService.Presentation.Security;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddDbContext<UsersDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Database")));
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();
builder.Services.AddSingleton<IJwtTokenGenerator, JwtTokenGenerator>();
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .Validate(options => Encoding.UTF8.GetByteCount(options.Secret) >= 32, "Jwt:Secret must contain at least 32 UTF-8 bytes.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.Issuer) && !string.IsNullOrWhiteSpace(options.Audience) && options.LifetimeMinutes > 0,
        "Jwt issuer, audience and a positive lifetime are required.")
    .ValidateOnStart();

var app = builder.Build();
if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Database")))
    throw new InvalidOperationException(
        $"ConnectionStrings:Database is required. The current environment is {app.Environment.EnvironmentName}. " +
        "For local development, set the connection string in this project's User Secrets and use its launch profile.");
if (Encoding.UTF8.GetByteCount(app.Configuration["InternalApi:Key"] ?? string.Empty) < 32)
    throw new InvalidOperationException("InternalApi:Key must contain at least 32 UTF-8 bytes.");

using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<UsersDbContext>().Database.MigrateAsync();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapGet("/internal/users/{id:guid}", async (Guid id, IAuthService authService, CancellationToken ct) =>
        await authService.UserExistsAsync(id, ct) ? Results.NoContent() : Results.NotFound())
    .ExcludeFromDescription()
    .AddEndpointFilter<InternalRequestFilter>();
app.Run();

public partial class Program { }
