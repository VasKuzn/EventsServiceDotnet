using System.Text.Json.Serialization;

namespace EventsService.Contracts;

public sealed record BookingConfirmed(
    [property: JsonPropertyName("bookingId")] Guid BookingId,
    [property: JsonPropertyName("eventId")] Guid EventId,
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("seatCount")] int SeatCount,
    [property: JsonPropertyName("confirmedAt")] DateTimeOffset ConfirmedAt);
