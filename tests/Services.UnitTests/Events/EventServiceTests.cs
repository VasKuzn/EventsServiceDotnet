using EventsService.Application.Caching;
using EventsService.Application.DataTransferObjects.Events;
using EventsService.Application.Interfaces.Caching;
using EventsService.Application.Interfaces.Events;
using EventsService.Application.Services;
using EventsService.Contracts;
using EventsService.Domain.Models;
using EventsService.Domain.SystemExceptions;
using Moq;

namespace Services.UnitTests.Events;

public sealed class EventServiceTests
{
    private static readonly DateTimeOffset StartAt = new(2035, 1, 1, 12, 0, 0, TimeSpan.FromHours(5));
    private static readonly EventCacheOptions CacheOptions = new()
    {
        EventTtl = TimeSpan.FromSeconds(45),
        TopEventsTtl = TimeSpan.FromMinutes(3)
    };
    private readonly Mock<IEventRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<ICacheService> _cache = new();
    private EventService Service => new(_repository.Object, _cache.Object, CacheOptions);

    [Fact]
    public async Task CreateEventAsync_PassesUtcTimesAndReturnsCreatedEvent()
    {
        var input = new CreateEventDto { Title = "Event", StartAt = StartAt, EndAt = StartAt.AddHours(1), TotalSeats = 4 };
        _repository.Setup(repo => repo.CreateEventAsync(It.IsAny<Event>(), CancellationToken.None))
            .ReturnsAsync((Event entity, CancellationToken _) => entity);

        var result = await Service.CreateEventAsync(input, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.Equal(input.Title, result.Title);
        Assert.Equal(input.StartAt.UtcDateTime, result.StartAt);
        Assert.Equal(input.EndAt.UtcDateTime, result.EndAt);
        Assert.Equal(4, result.AvailableSeats);
        _cache.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UpdateEventAsync_InvalidatesCardAfterRepositoryWrite()
    {
        var id = Guid.NewGuid();
        var input = new UpdateEventDto { Title = "Updated", StartAt = StartAt, EndAt = StartAt.AddHours(1), TotalSeats = 4 };
        var savedEvent = new TaskCompletionSource<Event?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _repository.Setup(repo => repo.UpdateEventAsync(It.Is<Event>(entity => entity.Id == id), CancellationToken.None))
            .Returns(savedEvent.Task);

        var update = Service.UpdateEventAsync(id, input, CancellationToken.None);
        _cache.VerifyNoOtherCalls();
        savedEvent.SetResult(input.ToEntity(id));
        var result = await update;

        Assert.NotNull(result);
        Assert.Equal(id, result.Id);
        Assert.Equal(input.Title, result.Title);
        _cache.Verify(cache => cache.RemoveAsync($"event:{id:D}", CancellationToken.None), Times.Once);
        _cache.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetEventsAsync_PassesFiltersAndKeepsTotalCountForEmptyPage()
    {
        var from = StartAt.UtcDateTime;
        var to = from.AddDays(1);
        IReadOnlyList<Event> items = [];
        _repository.Setup(repo => repo.GetEventsAsync("Workshop", from, to, 3, 5, CancellationToken.None))
            .ReturnsAsync((items, 7));

        var result = await Service.GetEventsAsync("Workshop", from, to, 3, 5);

        Assert.Empty(result.Items);
        Assert.Equal(7, result.TotalCount);
        Assert.Equal(3, result.Page);
        Assert.Equal(5, result.PageSize);
    }

    [Fact]
    public async Task GetEventAsync_ReturnsCachedEvent()
    {
        var entity = new CreateEventDto { Title = "Event", StartAt = StartAt, EndAt = StartAt.AddHours(1), TotalSeats = 4 }
            .ToEntity();
        var cachedEvent = EventResponseDto.FromEntity(entity);
        _cache.Setup(cache => cache.GetAsync<EventResponseDto>($"event:{entity.Id:D}", CancellationToken.None))
            .ReturnsAsync(cachedEvent);

        var result = await Service.GetEventAsync(entity.Id, CancellationToken.None);

        Assert.Equal(cachedEvent, result);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetEventAsync_ReadsDatabaseAndCachesResultOnCacheMiss()
    {
        var entity = new CreateEventDto { Title = "Event", StartAt = StartAt, EndAt = StartAt.AddHours(1), TotalSeats = 4 }
            .ToEntity();
        var key = $"event:{entity.Id:D}";
        _cache.Setup(cache => cache.GetAsync<EventResponseDto>(key, CancellationToken.None))
            .ReturnsAsync((EventResponseDto?)null);
        _repository.Setup(repo => repo.GetEventAsync(entity.Id, CancellationToken.None)).ReturnsAsync(entity);

        var result = await Service.GetEventAsync(entity.Id, CancellationToken.None);

        var expected = EventResponseDto.FromEntity(entity);
        Assert.Equal(expected, result);
        _cache.Verify(cache => cache.SetAsync(key, expected, CacheOptions.EventTtl, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task GetEventAsync_ThrowsWhenEventDoesNotExist()
    {
        var id = Guid.NewGuid();
        _repository.Setup(repo => repo.GetEventAsync(id, CancellationToken.None)).ReturnsAsync((Event?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => Service.GetEventAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task GetTopEventsAsync_ReturnsCachedEmptyRanking()
    {
        _cache.Setup(cache => cache.GetAsync<EventResponseDto[]>("events:top10", CancellationToken.None))
            .ReturnsAsync(Array.Empty<EventResponseDto>());

        var result = await Service.GetTopEventsAsync(CancellationToken.None);

        Assert.Empty(result);
        _repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetTopEventsAsync_CachesRankingOnCacheMiss()
    {
        var entity = new CreateEventDto { Title = "Event", StartAt = StartAt, EndAt = StartAt.AddHours(1), TotalSeats = 4 }
            .ToEntity();
        _cache.Setup(cache => cache.GetAsync<EventResponseDto[]>("events:top10", CancellationToken.None))
            .ReturnsAsync((EventResponseDto[]?)null);
        _repository.Setup(repo => repo.GetTopEventsAsync(CancellationToken.None))
            .ReturnsAsync(new[] { entity });

        var result = await Service.GetTopEventsAsync(CancellationToken.None);

        var expected = EventResponseDto.FromEntity(entity);
        Assert.Equal(expected, Assert.Single(result));
        _cache.Verify(cache => cache.SetAsync(
            "events:top10",
            It.Is<EventResponseDto[]>(events => events.Length == 1 && events[0] == expected),
            CacheOptions.TopEventsTtl,
            CancellationToken.None), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteEventAsync_ReflectsWhetherEventExisted(bool existed)
    {
        var id = Guid.NewGuid();
        _repository.Setup(repo => repo.DeleteEventAsync(id, CancellationToken.None)).ReturnsAsync(existed);

        if (existed)
        {
            Assert.True(await Service.DeleteEventAsync(id, CancellationToken.None));
            _cache.Verify(cache => cache.RemoveAsync($"event:{id:D}", CancellationToken.None), Times.Once);
        }
        else
            await Assert.ThrowsAsync<NotFoundException>(() => Service.DeleteEventAsync(id, CancellationToken.None));

        _cache.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveSeatsAsync_InvalidatesOnlyTheCardAfterSuccessfulReservation(bool reserved)
    {
        var booking = new BookingConfirmed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2, StartAt.AddDays(-1));
        _repository.Setup(repo => repo.ReserveSeatsAsync(
                booking.EventId, booking.BookingId, booking.SeatCount, booking.ConfirmedAt.UtcDateTime, CancellationToken.None))
            .ReturnsAsync(reserved);

        var result = await Service.ReserveSeatsAsync(booking, CancellationToken.None);

        Assert.Equal(reserved, result);
        _cache.Verify(cache => cache.RemoveAsync($"event:{booking.EventId:D}", CancellationToken.None),
            reserved ? Times.Once() : Times.Never());
        _cache.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReleaseSeatsAsync_InvalidatesOnlyTheCardAfterSuccessfulCancellation(bool released)
    {
        var booking = new BookingCancelled(Guid.NewGuid(), Guid.NewGuid());
        _repository.Setup(repo => repo.ReleaseSeatsAsync(booking.EventId, booking.BookingId, CancellationToken.None))
            .ReturnsAsync(released);

        var result = await Service.ReleaseSeatsAsync(booking, CancellationToken.None);

        Assert.Equal(released, result);
        _cache.Verify(cache => cache.RemoveAsync($"event:{booking.EventId:D}", CancellationToken.None),
            released ? Times.Once() : Times.Never());
        _cache.VerifyNoOtherCalls();
    }
}
