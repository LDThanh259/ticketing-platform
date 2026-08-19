using Ticketing.Core.Resources;

namespace Ticketing.Core.Exceptions;

/// <summary>
/// Base exception for all application domain & infrastructure exceptions.
/// Uses numeric business error codes (int).
/// </summary>
public abstract class BaseException : Exception
{
    public int ErrorCode { get; }
    public int StatusCode { get; }

    protected BaseException(int errorCode, string? message = null, int statusCode = 400, Exception? innerException = null)
        : base(message ?? BusinessErrorResource.GetMessage(errorCode), innerException)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }
}

public class DomainException : BaseException
{
    public DomainException(int errorCode, string? message = null)
        : base(errorCode, message, 400) { }
}

public class NotFoundException : BaseException
{
    public NotFoundException(int errorCode = BusinessErrorCodes.NotFound, string? message = null)
        : base(errorCode, message, 404) { }
}

public class ValidationException : BaseException
{
    public IDictionary<string, string[]> Errors { get; }

    public ValidationException(int errorCode = BusinessErrorCodes.ValidationError, string? message = null, IDictionary<string, string[]>? errors = null)
        : base(errorCode, message, 400)
    {
        Errors = errors ?? new Dictionary<string, string[]>();
    }
}

public class UnauthorizedException : BaseException
{
    public UnauthorizedException(int errorCode = BusinessErrorCodes.Unauthorized, string? message = null)
        : base(errorCode, message, 401) { }
}

public class ForbiddenException : BaseException
{
    public ForbiddenException(int errorCode = BusinessErrorCodes.Forbidden, string? message = null)
        : base(errorCode, message, 403) { }
}

public class ConflictException : BaseException
{
    public ConflictException(int errorCode = BusinessErrorCodes.Conflict, string? message = null)
        : base(errorCode, message, 409) { }
}
