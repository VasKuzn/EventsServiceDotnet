namespace EventsService.Application.Interfaces.Caching;

public interface ICacheService
{
    /// <summary>Returns null when the key is missing or the cache cannot be read.</summary>
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class;

    /// <summary>Stores the value with the given lifetime on a best-effort basis.</summary>
    Task SetAsync<T>(string key, T value, TimeSpan lifetime, CancellationToken cancellationToken = default) where T : class;

    /// <summary>Removes the key on a best-effort basis.</summary>
    Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}
