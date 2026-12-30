namespace EventsService.Application.Caching;

public sealed class EventCacheOptions
{
    public TimeSpan EventTtl { get; init; }
    public TimeSpan TopEventsTtl { get; init; }
}
