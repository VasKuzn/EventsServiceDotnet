using UsersService.Application.Interfaces.Auth;
using UsersService.Domain.Models;
using UsersService.Infrastructure.DataAccess;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace UsersService.Infrastructure.Repositories
{
    public sealed class UserRepository(UsersDbContext dbContext) : IUserRepository
    {
        public Task<bool> ExistsAsync(Guid id, CancellationToken ct) =>
            dbContext.Users.AnyAsync(user => user.Id == id && user.PasswordHash != "!", ct);

        public Task<User?> FindByLoginAsync(string login, CancellationToken ct)
        {
            return dbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Login == login, ct);
        }

        public Task UpdatePasswordHashAsync(Guid userId, string currentHash, string newHash, CancellationToken ct)
        {
            return dbContext.Users.Where(user => user.Id == userId && user.PasswordHash == currentHash)
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.PasswordHash, newHash), ct);
        }

        public async Task<bool> TryCreateAsync(User user, CancellationToken ct)
        {
            var entry = dbContext.Users.Add(user);
            try
            {
                await dbContext.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_users_login" })
            {
                entry.State = EntityState.Detached;
                return false;
            }
        }
    }
}
