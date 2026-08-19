using Microsoft.AspNetCore.Mvc.Filters;

namespace Ticketing.Infrastructure.Middleware;

/// <summary>
/// Global exception filter: any domain/infrastructure exception deriving from
/// BaseException is rendered as an RFC 7807 problem+json response with the
/// exception's status code and business error code instead of an unhandled 500.
/// </summary>
public sealed class BaseExceptionFilter : IAsyncExceptionFilter
{
    private readonly ILogger<BaseExceptionFilter> _logger;

    public BaseExceptionFilter(ILogger<BaseExceptionFilter> logger) => _logger = logger;

    public Task OnExceptionAsync(ExceptionContext context)
    {
        if (context.Exception is BaseException ex)
        {
            _logger.LogWarning(ex, "Request {Path} failed with business error {ErrorCode} ({Status}).",
                context.HttpContext.Request.Path, ex.ErrorCode, ex.StatusCode);

            context.Result = ApiProblem.Result(context.HttpContext, ex.StatusCode, ex.ErrorCode, ex.Message);
            context.ExceptionHandled = true;
        }

        return Task.CompletedTask;
    }
}