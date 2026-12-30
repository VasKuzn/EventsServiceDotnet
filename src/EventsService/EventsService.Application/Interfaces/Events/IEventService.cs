using EventsService.Application.DataTransferObjects.Events;
using EventsService.Contracts;

namespace EventsService.Application.Interfaces.Events
{
    public interface IEventService
    {
        public Task<bool> ReserveSeatsAsync(BookingConfirmed booking, CancellationToken ct);
        public Task<bool> ReleaseSeatsAsync(BookingCancelled booking, CancellationToken ct);
        public Task<EventResponseDto?> GetEventAsync(Guid id, CancellationToken cancellationToken);
        public Task<IReadOnlyList<EventResponseDto>> GetTopEventsAsync(CancellationToken cancellationToken);
        public Task<PaginatedResult<EventResponseDto>> GetEventsAsync(string? title, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken cancellationToken = default);
        public Task<EventResponseDto> CreateEventAsync(CreateEventDto eventModel, CancellationToken cancellationToken);
        public Task<EventResponseDto?> UpdateEventAsync(Guid id, UpdateEventDto eventModel, CancellationToken cancellationToken);
        public Task<bool> DeleteEventAsync(Guid id, CancellationToken cancellationToken);
    }
}
