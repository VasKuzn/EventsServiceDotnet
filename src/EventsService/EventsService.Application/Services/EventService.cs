using EventsService.Application.DataTransferObjects.Events;
using EventsService.Application.Interfaces.Caching;
using EventsService.Application.Interfaces.Events;
using EventsService.Contracts;
using EventsService.Domain.SystemExceptions;

namespace EventsService.Application.Services
{
    public sealed class EventService(IEventRepository eventRepository, ICacheService cache) : IEventService
    {
        private const string TopEventsCacheKey = "events:top10";
        private static readonly TimeSpan EventCacheLifetime = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan TopEventsCacheLifetime = TimeSpan.FromMinutes(2);

        public async Task<bool> ReserveSeatsAsync(BookingConfirmed booking, CancellationToken ct)
        {
            var reserved = await eventRepository.ReserveSeatsAsync(
                booking.EventId, booking.BookingId, booking.SeatCount, booking.ConfirmedAt.UtcDateTime, ct);
            if (reserved)
                await cache.RemoveAsync(EventCacheKey(booking.EventId));

            return reserved;
        }

        public async Task<bool> ReleaseSeatsAsync(BookingCancelled booking, CancellationToken ct)
        {
            var released = await eventRepository.ReleaseSeatsAsync(booking.EventId, booking.BookingId, ct);
            if (released)
                await cache.RemoveAsync(EventCacheKey(booking.EventId));

            return released;
        }

        public async Task<EventResponseDto> CreateEventAsync(CreateEventDto eventModel, CancellationToken cancellationToken)
        {
            var createdEvent = await eventRepository.CreateEventAsync(eventModel.ToEntity(), cancellationToken);
            return EventResponseDto.FromEntity(createdEvent);
        }

        public async Task<bool> DeleteEventAsync(Guid id, CancellationToken cancellationToken)
        {
            var deleted = await eventRepository.DeleteEventAsync(id, cancellationToken);
            if (!deleted)
                throw new NotFoundException($"Сущность с Id: {id} не найдена");

            await cache.RemoveAsync(EventCacheKey(id));
            return true;
        }

        public async Task<EventResponseDto?> GetEventAsync(Guid id, CancellationToken cancellationToken)
        {
            var key = EventCacheKey(id);
            var cachedEvent = await cache.GetAsync<EventResponseDto>(key, cancellationToken);
            if (cachedEvent is not null)
                return cachedEvent;

            var foundEvent = await eventRepository.GetEventAsync(id, cancellationToken);
            if (foundEvent is null)
                throw new NotFoundException($"Сущность с Id: {id} не найдена");

            var response = EventResponseDto.FromEntity(foundEvent);
            await cache.SetAsync(key, response, EventCacheLifetime, cancellationToken);
            return response;
        }

        public async Task<IReadOnlyList<EventResponseDto>> GetTopEventsAsync(CancellationToken cancellationToken)
        {
            var cachedEvents = await cache.GetAsync<EventResponseDto[]>(TopEventsCacheKey, cancellationToken);
            if (cachedEvents is not null)
                return cachedEvents;

            var events = await eventRepository.GetTopEventsAsync(cancellationToken);
            var response = events.Select(EventResponseDto.FromEntity).ToArray();
            await cache.SetAsync(TopEventsCacheKey, response, TopEventsCacheLifetime, cancellationToken);
            return response;
        }

        public async Task<PaginatedResult<EventResponseDto>> GetEventsAsync(string? title = null, DateTime? from = null, DateTime? to = null, int page = 1, int pageSize = 10, CancellationToken cancellationToken = default)
        {
            var (events, totalCount) = await eventRepository.GetEventsAsync(title, from, to, page, pageSize, cancellationToken);

            return new PaginatedResult<EventResponseDto>
            {
                Items = events.Select(EventResponseDto.FromEntity).ToList(),
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }

        public async Task<EventResponseDto?> UpdateEventAsync(Guid id, UpdateEventDto eventModel, CancellationToken cancellationToken)
        {
            var updatedEvent = await eventRepository.UpdateEventAsync(eventModel.ToEntity(id), cancellationToken);
            if (updatedEvent is null)
                throw new NotFoundException($"Сущность с Id: {id} не найдена");

            await cache.RemoveAsync(EventCacheKey(id));
            return EventResponseDto.FromEntity(updatedEvent);
        }

        private static string EventCacheKey(Guid id) => $"event:{id:D}";
    }
}
