namespace BookingsService.Application.Interfaces;

public sealed class DependencyUnavailableException(string service, Exception? inner = null)
    : Exception($"The {service} service is unavailable.", inner);
