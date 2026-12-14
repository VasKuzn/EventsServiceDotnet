using EventsService.Domain.Models;
using EventsService.Infrastructure.DataAccess.Configurations;
using Microsoft.EntityFrameworkCore;

namespace EventsService.Infrastructure.DataAccess;

public sealed class EventsDbContext(DbContextOptions<EventsDbContext> options) : DbContext(options)
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<SeatReservation> SeatReservations => Set<SeatReservation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new EventConfiguration());
        modelBuilder.ApplyConfiguration(new SeatReservationConfiguration());
    }
}
