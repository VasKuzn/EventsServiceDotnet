using EventsService.Application.DataTransferObjects.Events;
using EventsService.Application.Interfaces.Events;
using EventsService.Application.Services;
using EventsService.Domain.Models;
using EventsService.Domain.SystemExceptions;
using Moq;

namespace Services.UnitTests.Events;

public sealed class EventServiceTests
{
    private static readonly DateTimeOffset StartAt = new(2035, 1, 1, 12, 0, 0, TimeSpan.FromHours(5));
    private readonly Mock<IEventRepository> _repository = new(MockBehavior.Strict);
    private EventService Service => new(_repository.Object);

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
    }

    [Fact]
    public async Task UpdateEventAsync_PassesEventIdAndReturnsSavedEvent()
    {
        var id = Guid.NewGuid();
        var input = new UpdateEventDto { Title = "Updated", StartAt = StartAt, EndAt = StartAt.AddHours(1), TotalSeats = 4 };
        _repository.Setup(repo => repo.UpdateEventAsync(It.Is<Event>(entity => entity.Id == id), CancellationToken.None))
            .ReturnsAsync((Event entity, CancellationToken _) => entity);

        var result = await Service.UpdateEventAsync(id, input, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(id, result.Id);
        Assert.Equal(input.Title, result.Title);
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
    public async Task GetEventAsync_ThrowsWhenEventDoesNotExist()
    {
        var id = Guid.NewGuid();
        _repository.Setup(repo => repo.GetEventAsync(id, CancellationToken.None)).ReturnsAsync((Event?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => Service.GetEventAsync(id, CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteEventAsync_ReflectsWhetherEventExisted(bool existed)
    {
        var id = Guid.NewGuid();
        _repository.Setup(repo => repo.DeleteEventAsync(id, CancellationToken.None)).ReturnsAsync(existed);

        if (existed)
            Assert.True(await Service.DeleteEventAsync(id, CancellationToken.None));
        else
            await Assert.ThrowsAsync<NotFoundException>(() => Service.DeleteEventAsync(id, CancellationToken.None));
    }
}
