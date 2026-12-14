using EventsService.Domain.SystemExceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace EventsService.Presentation.Exceptions;

internal sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment,
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var status = exception switch
        {
            ValidationException or EventAlreadyStartedException => StatusCodes.Status400BadRequest,
            NotFoundException => StatusCodes.Status404NotFound,
            NoAvailableSeatsException => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError
        };

        if (status >= StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Request failed with status {StatusCode}", status);

        context.Response.StatusCode = status;
        var problemDetails = new ProblemDetails
        {
            Status = status,
            Title = ReasonPhrases.GetReasonPhrase(status),
            Detail = status >= StatusCodes.Status500InternalServerError && !environment.IsDevelopment()
                ? ReasonPhrases.GetReasonPhrase(status)
                : exception.Message
        };

        if (exception is ValidationException { PropertyName: not null } validation)
        {
            problemDetails.Extensions["errors"] = new Dictionary<string, string[]>
            {
                [validation.PropertyName] = [validation.Message]
            };
        }

        return problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = problemDetails
        });
    }
}
