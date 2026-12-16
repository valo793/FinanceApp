using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace FinanceApp.Api.Middleware;

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (statusCode, title) = exception switch
        {
            KeyNotFoundException => (StatusCodes.Status404NotFound, exception.Message),
            ValidationException ve => (StatusCodes.Status400BadRequest, string.Join("; ", ve.Errors.Select(e => e.ErrorMessage))),
            UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "Acesso negado."),
            FinanceApp.Infrastructure.Services.MarketSourceUnavailableException => (StatusCodes.Status503ServiceUnavailable, "A fonte de cotações não respondeu. Tente de novo em instantes."),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Os dados foram alterados por outra operação. Recarregue e tente de novo."),
            // Entities guard their own rules with these; elsewhere they still mean a server fault.
            InvalidOperationException or ArgumentException when IsDomainRule(exception) => (StatusCodes.Status400BadRequest, exception.Message),
            _ => (StatusCodes.Status500InternalServerError, "Erro interno do servidor.")
        };

        if (statusCode == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception");
        }

        httpContext.Response.StatusCode = statusCode;

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Type = $"https://httpstatuses.com/{statusCode}"
        };

        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }

    private static bool IsDomainRule(Exception exception) =>
        exception.TargetSite?.DeclaringType?.Assembly == typeof(FinanceApp.Domain.Entities.Transaction).Assembly;
}
