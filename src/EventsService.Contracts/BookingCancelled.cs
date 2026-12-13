using System.Text.Json.Serialization;

namespace EventsService.Contracts;

public sealed record BookingCancelled(
    [property: JsonPropertyName("bookingId")] Guid BookingId,
    [property: JsonPropertyName("eventId")] Guid EventId);
