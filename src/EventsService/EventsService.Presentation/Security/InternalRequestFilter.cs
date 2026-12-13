using System.Security.Cryptography;
using System.Text;

namespace EventsService.Presentation.Security;

internal sealed class InternalRequestFilter(IConfiguration configuration) : IEndpointFilter
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(configuration["InternalApi:Key"]!);

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.Request.Headers.TryGetValue("X-Internal-Key", out var key) &&
            key.Count == 1 && CryptographicOperations.FixedTimeEquals(_key, Encoding.UTF8.GetBytes(key.ToString())))
        {
            return next(context);
        }

        return ValueTask.FromResult<object?>(Results.Unauthorized());
    }
}
