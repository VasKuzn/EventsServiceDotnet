using UsersService.Domain.Models;

namespace UsersService.Application.Interfaces.Auth
{
    public interface IUserRepository
    {
        public Task<bool> ExistsAsync(Guid id, CancellationToken ct);
        public Task<User?> FindByLoginAsync(string login, CancellationToken ct);
        public Task<bool> TryCreateAsync(User user, CancellationToken ct);
        public Task UpdatePasswordHashAsync(Guid userId, string currentHash, string newHash, CancellationToken ct);
    }
}
