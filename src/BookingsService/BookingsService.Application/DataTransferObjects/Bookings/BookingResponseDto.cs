using BookingsService.Domain.Enums;
using BookingsService.Domain.Models;

namespace BookingsService.Application.DataTransferObjects.Bookings
{
    public record BookingResponseDto
    {
        public Guid Id { get; private set; }

        public Guid EventId { get; private set; }

        public Guid UserId { get; private set; }

        public BookingStatus Status { get; private set; }

        public DateTime CreatedAt { get; private set; }

        public DateTime? ProcessedAt { get; private set; }

        public static BookingResponseDto FromEntity(Booking entity) => new()
        {
            Id = entity.Id,
            EventId = entity.EventId,
            UserId = entity.UserId,
            Status = entity.Status,
            CreatedAt = entity.CreatedAt,
            ProcessedAt = entity.ProcessedAt
        };
    }
}
