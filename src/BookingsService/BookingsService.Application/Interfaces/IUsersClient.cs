namespace BookingsService.Application.Interfaces;

public interface IUsersClient
{
    Task<bool> ExistsAsync(Guid userId, CancellationToken ct);
}
