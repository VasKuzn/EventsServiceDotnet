using BookingsService.Domain.Models;
using Microsoft.EntityFrameworkCore;

namespace BookingsService.Infrastructure.DataAccess;

public sealed class BookingsDbContext(DbContextOptions<BookingsDbContext> options) : DbContext(options)
{
    public DbSet<Booking> Bookings => Set<Booking>();
    internal DbSet<BookingOutboxMessage> BookingOutbox => Set<BookingOutboxMessage>();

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
        booking.HasIndex(item => new { item.UserId, item.Status });
        booking.HasIndex(item => new { item.Status, item.CreatedAt });

        var outbox = modelBuilder.Entity<BookingOutboxMessage>();
        outbox.ToTable("booking_outbox");
        outbox.HasKey(message => message.Id);
        outbox.Property(message => message.Id).HasColumnName("id").ValueGeneratedOnAdd();
        outbox.Property(message => message.BookingId).HasColumnName("booking_id");
        outbox.Property(message => message.EventId).HasColumnName("event_id");
        outbox.Property(message => message.UserId).HasColumnName("user_id");
        outbox.Property(message => message.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        outbox.Property(message => message.OccurredAt).HasColumnName("occurred_at");
    }
}
