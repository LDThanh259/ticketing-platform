using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Application.Abstractions;

/// <summary>
/// Quyết định chiến lược upload dựa trên kích thước khai báo — server tự tính,
/// client không chọn (tránh việc nói dối để né validate).
/// </summary>
public interface IUploadStrategyResolver
{
    UploadStrategy Resolve(long sizeBytes);
}
