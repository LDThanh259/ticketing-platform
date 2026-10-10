using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Ticketing.Core.Resources;

namespace Ticketing.Infrastructure.Middleware;

public static class ApiProblem
{
    public static async Task WriteAsync(HttpContext context, int status, int code, string? detail = null)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(BuildPayload(status, code, detail, context.TraceIdentifier)));
    }

    public static ContentResult Result(
        HttpContext context,
        int status,
        int code,
        string? detail = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new ContentResult
        {
            StatusCode = status,
            ContentType = "application/problem+json",
            Content = JsonSerializer.Serialize(
                BuildPayload(status, code, detail, context.TraceIdentifier, extensions))
        };
    }

    /// <summary>
    /// Cùng payload với <see cref="Result"/> nhưng trả <see cref="IResult"/> cho minimal API.
    /// MVC filter cần <c>ContentResult</c>; minimal API endpoint cần <c>IResult</c> — hai
    /// kiểu này KHÔNG liên hệ thừa kế với nhau, nên phải có cả hai cổng vào cùng builder.
    /// </summary>
    public static IResult Problem(
        HttpContext context,
        int status,
        int code,
        string? detail = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        return new ProblemJsonResult(
            status,
            JsonSerializer.Serialize(BuildPayload(status, code, detail, context.TraceIdentifier, extensions)));
    }

    private sealed class ProblemJsonResult(int status, string json) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = status;
            httpContext.Response.ContentType = "application/problem+json";
            await httpContext.Response.WriteAsync(json, httpContext.RequestAborted);
        }
    }

    public static int CodeForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => BusinessErrorCodes.ValidationError,
        StatusCodes.Status401Unauthorized => BusinessErrorCodes.Unauthorized,
        StatusCodes.Status403Forbidden => BusinessErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => BusinessErrorCodes.NotFound,
        StatusCodes.Status409Conflict => BusinessErrorCodes.Conflict,
        StatusCodes.Status429TooManyRequests => BusinessErrorCodes.RateLimited,
        StatusCodes.Status500InternalServerError => BusinessErrorCodes.InternalError,
        StatusCodes.Status502BadGateway => BusinessErrorCodes.BadGateway,
        StatusCodes.Status503ServiceUnavailable => BusinessErrorCodes.DependencyUnavailable,
        _ => BusinessErrorCodes.InternalError
    };

    private static Dictionary<string, object?> BuildPayload(
        int status,
        int code,
        string? detail,
        string correlationId,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var message = BusinessErrorResource.GetMessage(code, detail);
        var payload = new Dictionary<string, object?>
        {
            ["type"] = $"https://httpstatuses.com/{status}",
            ["title"] = ReasonPhrases.GetReasonPhrase(status),
            ["status"] = status,
            ["code"] = code,
            ["message"] = message,
            ["correlationId"] = correlationId
        };

        if (!string.IsNullOrEmpty(detail))
        {
            payload["detail"] = detail;
        }

        // RFC 7807 extension members. Opt-in per call site so the shared Problem Details
        // shape (type/title/status/code/message/correlationId) stays byte-identical for
        // every endpoint that does not need extra business data.
        if (extensions is not null)
        {
            foreach (var (key, value) in extensions)
            {
                if (!payload.ContainsKey(key))
                {
                    payload[key] = value;
                }
            }
        }

        return payload;
    }
}
