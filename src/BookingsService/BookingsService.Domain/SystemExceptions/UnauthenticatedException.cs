namespace BookingsService.Domain.SystemExceptions
{
    public sealed class UnauthenticatedException() : Exception("The authenticated user no longer exists.")
    {
    }
}
