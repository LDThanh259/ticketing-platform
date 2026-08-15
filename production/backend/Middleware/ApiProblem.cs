using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace Ticketing.Api.Middleware;

public static class ApiProblem
{
    public static async Task WriteAsync(HttpContext context, int status, string code, string? detail = null)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(BuildPayload(status, code, detail, context.TraceIdentifier)));
    }

    public static ContentResult Result(HttpContext context, int status, string code, string? detail = null)
    {
        return new ContentResult
        {
            StatusCode = status,
            ContentType = "application/problem+json",
            Content = JsonSerializer.Serialize(BuildPayload(status, code, detail, context.TraceIdentifier))
        };
    }

    public static string CodeForStatus(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "validation_error",
        StatusCodes.Status401Unauthorized => "unauthorized",
        StatusCodes.Status403Forbidden => "forbidden",
        StatusCodes.Status404NotFound => "not_found",
        StatusCodes.Status409Conflict => "conflict",
        StatusCodes.Status429TooManyRequests => "rate_limited",
        StatusCodes.Status500InternalServerError => "internal_error",
        StatusCodes.Status502BadGateway => "bad_gateway",
        _ => "error"
    };

    private static Dictionary<string, object?> BuildPayload(int status, string code, string? detail, string correlationId)
    {
        var payload = new Dictionary<string, object?>
        {
            ["type"] = $"https://httpstatuses.com/{status}",
            ["title"] = ReasonPhrases.GetReasonPhrase(status),
            ["status"] = status,
            ["code"] = code,
            ["correlationId"] = correlationId
        };

        if (!string.IsNullOrEmpty(detail))
        {
            payload["detail"] = detail;
        }

        return payload;
    }
}
