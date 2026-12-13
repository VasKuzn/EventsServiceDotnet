using BookingsService.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace BookingsService.Infrastructure.DataAccess;

public sealed class BookingsDbContext(DbContextOptions<BookingsDbContext> options) : DbContext(options)
{
    public DbSet<Booking> Bookings => Set<Booking>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var booking = modelBuilder.Entity<Booking>();
        booking.ToTable("bookings");
        booking.HasKey(item => item.Id);
        booking.Property(item => item.Id).HasColumnName("id").ValueGeneratedNever();
        booking.Property(item => item.EventId).HasColumnName("event_id");
        booking.Property(item => item.UserId).HasColumnName("user_id");
        booking.Property(item => item.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        booking.Property(item => item.CreatedAt).HasColumnName("created_at");
        booking.Property(item => item.ProcessedAt).HasColumnName("processed_at");
        booking.Property(item => item.ReservationFailure).HasColumnName("reservation_failure").HasConversion<string>().HasMaxLength(20);
        booking.Property(item => item.ReleasePending).HasColumnName("release_pending");
        booking.HasIndex(item => new { item.UserId, item.Status });
        booking.HasIndex(item => new { item.Status, item.CreatedAt });
        booking.HasIndex(item => item.ReleasePending).HasFilter("release_pending");
    }
}
