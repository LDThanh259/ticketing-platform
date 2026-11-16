# UC27-03 — Gửi thông báo realtime qua API tích hợp

## Tóm tắt chức năng

Machine client được policy và OAuth scope cho phép gửi payload realtime tới user cụ thể. Controller kiểm UserId và giới hạn payload 32 KiB trước khi gọi SignalR group theo user. Endpoint không ghi Notification database; SignalR service bắt lỗi transport và log nhưng không rethrow nên controller có thể vẫn trả success.

## Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| ID | UC27-03 |
| Tên | Gửi thông báo realtime qua API tích hợp |
| Mô tả | Yêu cầu internal SignalR fanout tới group của một user. |
| Actors | Dịch vụ tích hợp có NotificationInternalSend và OAuth scope notification.internal.send. |
| Priority | **Cần xác nhận:** catalog use case không quy định mức ưu tiên. |
| Trigger | Dịch vụ tích hợp yêu cầu phát payload realtime. |
| Preconditions | Machine client đã xác thực và policy/scope được cấp. |
| Postconditions | Payload được gửi tới group hoặc lỗi transport được service log. |
| Basic flow | 1. Validate UserId khác Guid.Empty. 2. Ước lượng payload size. 3. Nếu <=32 KiB gọi ReceiveNotification trên group UserId. 4. Log metadata, trả true. |
| Alternative flow | Không có. |
| Exception flow | 400 UserId rỗng/payload vượt giới hạn; 401/403 machine authentication/policy. |
| Business rules | Không tạo Notification/Log; payload không ghi log; SignalR service catch lỗi và không rethrow. |
| Non-functional requirements | Payload tối đa 32 KiB; không log nội dung PII; không có transaction database. |

## Sequence diagram

![SEQ-UC27-03 — Gửi thông báo realtime qua API tích hợp](../diagrams/sequence/by-usecase/seq-UC27-03.png)

[Mở file Draw.io](../diagrams/sequence/by-usecase/seq-UC27-03.drawio)

## Bảng dữ liệu liên quan

Không có bảng được đọc/ghi; không có SQL hoặc transaction database.

## Mapping hành động người dùng và database

### 1. Gửi thông báo realtime qua API tích hợp

- **Handler:** `SignalRInternalController.SendNotification` → `ISignalRNotificationService.SendNotificationToUserAsync`.
- **Access:** Policy `NotificationInternalSend`; OAuth scope `notification.internal.send`, machine client.
- **Request:** `POST /api/internal/signalr/send` với JSON `UserId`, `Payload`.
- **Response:** 200 `ApiResponse<bool>` true khi lời gọi service hoàn tất.
- **Errors:** 400 UserId rỗng hoặc payload >32 KiB; 401/403 theo machine policy/scope.
- **Database behavior theo thứ tự:** Validate body và size; không truy cập database. Gọi `Clients.Group(UserId.ToString()).ReceiveNotification(payload)`. Service catch/log transport exception rồi return, nên controller có thể trả 200 dù fanout thất bại. Không có DML để rollback.

```sql
-- Không có SQL hoặc transaction database.
-- Side effect là SignalR fanout tới group mang tên UserId.
```
