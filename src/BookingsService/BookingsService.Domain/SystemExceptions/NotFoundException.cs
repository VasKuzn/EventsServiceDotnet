namespace BookingsService.Domain.SystemExceptions
{
    public class NotFoundException(string message) : Exception(message)
    {
    }
}
