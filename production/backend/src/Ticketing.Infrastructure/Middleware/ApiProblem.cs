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

    public static ContentResult Result(HttpContext context, int status, int code, string? detail = null)
    {
        return new ContentResult
        {
            StatusCode = status,
            ContentType = "application/problem+json",
            Content = JsonSerializer.Serialize(BuildPayload(status, code, detail, context.TraceIdentifier))
        };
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
        _ => BusinessErrorCodes.InternalError
    };

    private static Dictionary<string, object?> BuildPayload(int status, int code, string? detail, string correlationId)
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

        return payload;
    }
}
