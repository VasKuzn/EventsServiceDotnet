using EventsService.Contracts;
using System.Text.Json;

namespace Services.UnitTests.Contracts;

public sealed class BookingContractTests
{
    [Fact]
    public void BookingConfirmed_HasStableTopicAndMinimalPayload()
    {
        var message = new BookingConfirmed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow);
        var json = JsonSerializer.SerializeToElement(message);

        Assert.Equal("booking-confirmed", BookingTopics.BookingConfirmed);
        Assert.Equal(new[] { "bookingId", "confirmedAt", "eventId", "seatCount", "userId" },
            json.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.Equal(message.BookingId, json.GetProperty("bookingId").GetGuid());
        Assert.Equal(message.EventId, json.GetProperty("eventId").GetGuid());
        Assert.Equal(message.UserId, json.GetProperty("userId").GetGuid());
        Assert.Equal(message.SeatCount, json.GetProperty("seatCount").GetInt32());
        Assert.Equal(message.ConfirmedAt, json.GetProperty("confirmedAt").GetDateTimeOffset());
        Assert.Equal(message, json.Deserialize<BookingConfirmed>());
    }
}
