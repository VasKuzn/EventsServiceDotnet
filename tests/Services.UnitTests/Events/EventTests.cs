using EventsService.Domain.Models;
using EventsService.Domain.SystemExceptions;

namespace Services.UnitTests.Events;

public sealed class EventTests
{
    private static readonly DateTime StartAt = new(2035, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_RejectsBlankTitle(string title)
    {
        Assert.Throws<ValidationException>(() => Event.Create(Guid.NewGuid(), title, null, StartAt, StartAt.AddHours(1), 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsInvalidDuration(int hours)
    {
        Assert.Throws<ValidationException>(() => Event.Create(Guid.NewGuid(), "Event", null, StartAt, StartAt.AddHours(hours), 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveCapacity(int capacity)
    {
        Assert.Throws<ValidationException>(() => CreateEvent(Guid.NewGuid(), capacity));
    }

    [Fact]
    public void ReserveSeats_TakesOneSeatAndRejectsAnotherWhenSoldOut()
    {
        var eventEntity = CreateEvent(Guid.NewGuid(), 1);
        var beforeStart = StartAt.AddMinutes(-1);

        eventEntity.ReserveSeats(beforeStart);

        Assert.Equal(0, eventEntity.AvailableSeats);
        Assert.Throws<NoAvailableSeatsException>(() => eventEntity.ReserveSeats(beforeStart));
        Assert.Equal(0, eventEntity.AvailableSeats);
    }

    [Fact]
    public void ReserveSeats_RejectsAtStartTime()
    {
        var eventEntity = CreateEvent(Guid.NewGuid(), 1);

        Assert.Throws<EventAlreadyStartedException>(() => eventEntity.ReserveSeats(StartAt));
        Assert.Equal(1, eventEntity.AvailableSeats);
    }

    [Fact]
    public void ReleaseSeats_RecoversCapacity_AndRejectsAnExtraRelease()
    {
        var eventEntity = CreateEvent(Guid.NewGuid(), 1);
        eventEntity.ReserveSeats(StartAt.AddMinutes(-1));

        eventEntity.ReleaseSeats();

        Assert.Equal(1, eventEntity.AvailableSeats);
        Assert.Throws<ValidationException>(() => eventEntity.ReleaseSeats());
        Assert.Equal(1, eventEntity.AvailableSeats);
    }

    [Fact]
    public void ReserveAndReleaseSeats_UseRequestedQuantity()
    {
        var eventEntity = CreateEvent(Guid.NewGuid(), 3);

        eventEntity.ReserveSeats(StartAt.AddMinutes(-1), 2);

        Assert.Equal(1, eventEntity.AvailableSeats);
        Assert.Throws<NoAvailableSeatsException>(() => eventEntity.ReserveSeats(StartAt.AddMinutes(-1), 2));
        eventEntity.ReleaseSeats(2);
        Assert.Equal(3, eventEntity.AvailableSeats);
    }

    [Fact]
    public void UpdateDetails_CapacityChangeKeepsReservedSeats()
    {
        var eventEntity = CreateEvent(Guid.NewGuid(), 5);
        eventEntity.TryReserveSeats(2);
        var update = CreateEvent(eventEntity.Id, 7);

        eventEntity.UpdateDetails(update);

        Assert.Equal(7, eventEntity.TotalSeats);
        Assert.Equal(5, eventEntity.AvailableSeats);
    }

    [Fact]
    public void UpdateDetails_RejectsCapacityBelowReservedSeats()
    {
        var eventEntity = CreateEvent(Guid.NewGuid(), 5);
        eventEntity.TryReserveSeats(2);
        var update = CreateEvent(eventEntity.Id, 1);

        Assert.Throws<ValidationException>(() => eventEntity.UpdateDetails(update));
        Assert.Equal(5, eventEntity.TotalSeats);
        Assert.Equal(3, eventEntity.AvailableSeats);
    }

    private static Event CreateEvent(Guid id, int capacity) =>
        Event.Create(id, "Event", null, StartAt, StartAt.AddHours(1), capacity);
}
