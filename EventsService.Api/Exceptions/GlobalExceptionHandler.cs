using EventsService.Domain.SystemExceptions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace EventsService.Api.Exceptions
{
    public class GlobalExceptionHandler(
        ILogger<GlobalExceptionHandler> logger,
        IHostEnvironment environment,
        IProblemDetailsService problemDetailsService) : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
        {
            var exceptionMessage = exception.Message;
            logger.LogError(
                exception,
                "Error Message: {exceptionMessage}, Time of occurrence {time}",
                exceptionMessage, DateTime.UtcNow);

            var (statusCode, title, type) = MapException(exception);
            httpContext.Response.StatusCode = statusCode;
            if (statusCode == StatusCodes.Status401Unauthorized)
                httpContext.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;


            var detail = statusCode == StatusCodes.Status500InternalServerError && !environment.IsDevelopment()
                ? "An internal server error has occurred. Please try again later."
                : exceptionMessage;

            var problemDetails = new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Type = type,
                Detail = detail
            };

            if (exception is ValidationException { PropertyName: not null } validationException)
            {
                problemDetails.Extensions["errors"] = new Dictionary<string, string[]>
                {
                    [validationException.PropertyName] = [validationException.Message]
                };
            }

            return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                Exception = exception,
                ProblemDetails = problemDetails
            });
        }

        private static (int StatusCode, string Title, string Type) MapException(Exception ex)
        => ex switch
        {
            ValidationException or EventAlreadyStartedException => (StatusCodes.Status400BadRequest, "Bad Request",
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.1"),
            UnauthenticatedException => (StatusCodes.Status401Unauthorized, "Unauthorized",
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.2"),
            ForbiddenException => (StatusCodes.Status403Forbidden, "Forbidden",
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.4"),
            NotFoundException => (StatusCodes.Status404NotFound, "Not Found",
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5"),
            NoAvailableSeatsException or BookingStateException or ActiveBookingLimitExceededException => (StatusCodes.Status409Conflict, "Conflict",
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.10"),
            _ => (StatusCodes.Status500InternalServerError, "Internal Server Error",
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1")
        };
    }
}
