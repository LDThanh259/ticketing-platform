# Ticketing.Core

Thư viện lõi (primitives) dùng chung cho toàn bộ Modular Monolith. Không được phép tham chiếu tới bất kỳ module nào khác.

## Vai trò

Ticketing.Core chứa các thành phần "thuần" nhất của hệ thống — không phụ thuộc ASP.NET, EF Core hay storage:

| Thư mục | Nội dung |
|---|---|
| `Abstractions/` | Contract dùng chung: `ICurrentUserContext`, `IDateTimeProvider` |
| `Exceptions/` | `BaseException` — gốc của toàn bộ exception nghiệp vụ, mang `StatusCode` + `ErrorCode` |
| `Extensions/` | Extension methods: `DateTimeExtensions`, `EnumerableExtensions`, `StringExtensions` |
| `Models/Paging/` | `PagedRequest` / `PagedResult<T>` — chuẩn phân trang toàn hệ thống |
| `Models/Responses/` | `ApiResponse<T>` — envelope phản hồi API thống nhất |
| `Resources/` | `BusinessErrorCodes` (mã lỗi int), `BusinessErrorResource` (resx messages), `NotificationTemplateConstants` |
| `Utilities/` | `DateTimeUtils` |

## Quy ước chung

### ApiResponse\<T\> — envelope phản hồi

Mọi endpoint trả về JSON theo cấu trúc:

```json
{
  "success": true,
  "data": { ... },
  "errorCode": null,
  "message": "optional message",
  "timestamp": "2026-08-22T10:00:00Z"
}
```

- Thành công: `success = true`, `data` chứa payload.
- Thất bại (trả trong body HTTP 2xx/4xx tuỳ controller): `success = false`, `errorCode` là mã nghiệp vụ int, `message` lấy từ `BusinessErrorResource`.

### PagedResult\<T\>

```json
{
  "items": [ ... ],
  "totalCount": 42,
  "pageNumber": 1,
  "pageSize": 20,
  "totalPages": 3,
  "hasNext": true,
  "hasPrevious": false
}
```

### BusinessErrorCodes (trích)

| Code | Ý nghĩa |
|---|---|
| `ValidationError` | Dữ liệu đầu vào không hợp lệ (400) |
| `Unauthorized` | Chưa đăng nhập / token hết hạn (401) |
| `Forbidden` | Không có quyền (403) |
| `NotFound` | Không tìm thấy tài nguyên (404) |
| `Conflict` | Xung đột trạng thái (409) |
| `RateLimited` | Bị giới hạn tần suất (429) |
| `InternalError` | Lỗi hệ thống (500) |
| `BadGateway` | Lỗi upstream (502) |
| `UserNotFound`, `CsrfInvalid`, ... | Mã chuyên biệt theo nghiệp vụ |

## Cách dùng

```csharp
// Trong service/controller
return Ok(ApiResponse<List<EventDto>>.Ok(items, "Fetched events"));

// Ném lỗi nghiệp vụ — BaseExceptionFilter bắt và trả problem+json
throw new NotFoundException(BusinessErrorCodes.NotFound, "Event không tồn tại");
```

## Quy tắc phụ thuộc

- `Ticketing.Core` ← mọi project khác đều có thể tham chiếu.
- Bản thân Core **không được** tham chiếu module/infrastructure nào.
