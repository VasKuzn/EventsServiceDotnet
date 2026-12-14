using Microsoft.EntityFrameworkCore;
using UsersService.Domain.Models;
using UsersService.Infrastructure.DataAccess.Configurations;

namespace UsersService.Infrastructure.DataAccess;

public sealed class UsersDbContext(DbContextOptions<UsersDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfiguration(new UserConfiguration());
}
