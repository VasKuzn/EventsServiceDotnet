using EventsService.Domain.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventsService.Infrastructure.DataAccess.Configurations;

internal sealed class SeatReservationConfiguration : IEntityTypeConfiguration<SeatReservation>
{
    public void Configure(EntityTypeBuilder<SeatReservation> builder)
    {
        builder.ToTable("seat_reservations");
        builder.HasKey(reservation => new { reservation.EventId, reservation.BookingId });
        builder.Property(reservation => reservation.EventId).HasColumnName("event_id");
        builder.Property(reservation => reservation.BookingId).HasColumnName("booking_id");
        builder.Property(reservation => reservation.IsReleased).HasColumnName("is_released");
        builder.Property(reservation => reservation.SeatCount).HasColumnName("seat_count").HasDefaultValue(1);
        builder.HasOne<Event>().WithMany().HasForeignKey(reservation => reservation.EventId).OnDelete(DeleteBehavior.Cascade);
    }
}
