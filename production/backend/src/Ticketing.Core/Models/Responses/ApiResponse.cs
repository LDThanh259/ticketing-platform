using Ticketing.Core.Resources;

namespace Ticketing.Core.Models.Responses;

/// <summary>
/// Unified API response envelope model with numeric business error codes (int).
/// </summary>
public record ApiResponse<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public int? ErrorCode { get; init; }
    public string? Message { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;

    public static ApiResponse<T> Ok(T data, string? message = null) =>
        new()
        {
            Success = true,
            Data = data,
            Message = message
        };

    public static ApiResponse<T> Fail(int errorCode, string? message = null) =>
        new()
        {
            Success = false,
            ErrorCode = errorCode,
            Message = message ?? BusinessErrorResource.GetMessage(errorCode)
        };
}

public record ApiErrorPayload
{
    public int Code { get; init; }
    public string Message { get; init; } = null!;
    public string? Detail { get; init; }
    public string? CorrelationId { get; init; }
    public IDictionary<string, string[]>? ValidationErrors { get; init; }
}
