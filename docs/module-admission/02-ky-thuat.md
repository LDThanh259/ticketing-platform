# Admission — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Xác minh và ghi nhận vào cổng đúng một lần. Dependency chung: Đề xuất: Ticketing, Identity và PostgreSQL; báo cáo đọc check-in.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Admission"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [AdmissionModuleExtensions.cs](../../production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

Module không có EF model snapshot hiện hữu trong production. Schema đề xuất, nếu có, được ghi trong [hợp đồng chung](../00-tong-quan/hop-dong-chung.md) và từng feature; không được migrate trước khi contract, ownership và rollback được review.

### Dependency và cấu hình

- Thư viện/service/module: Đề xuất: Ticketing, Identity và PostgreSQL; báo cáo đọc check-in.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Admission__OfflineWindowMinutes (đề xuất).
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="ADMISSION-001"></a>
## ADMISSION-001 — Xác minh QR trước check-in

### Ví dụ contract tĩnh

Request POST /api/admission/validate:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |
| RATE_LIMITED | 429 | Vượt giới hạn | Actor/IP vượt quota đã cấu hình |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | POST /api/admission/validate |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [AdmissionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs:1) — `Task<TicketValidationResult> ValidateTicketAsync(Guid showId, string qrToken, Guid staffId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<TicketValidationResult> ValidateTicketAsync(Guid showId, string qrToken, Guid staffId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

showId uuid; qrToken string1..4096; staff từ session.

### Response

200 {valid:boolean,ticketId?:uuid,reason:Valid|InvalidToken|WrongShow|Expired|Revoked|AlreadyUsed};401/403/429.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực staff được gán đúng show.
2. Parse token giới hạn chiều dài.
3. Xác minh signature/kid/version/expiry.
4. Đọc ticket và so show/status.
5. Trả Valid hoặc reason; không đổi trạng thái.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có QR verification và scope phân công show.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Tạo online validation; QR không hợp lệ trả reason nhưng không lộ PII; giới hạn 4096 ký tự token và rate limit đề xuất120/phút/staff.

<a id="ADMISSION-002"></a>
## ADMISSION-002 — Check-in vé atomic chống quét lặp

### Ví dụ contract tĩnh

Request POST /api/admission/check-ins:

~~~json
{
  "resourceId": "11111111-1111-1111-1111-111111111111"
}
~~~

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | POST /api/admission/check-ins |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [AdmissionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs:1) — `Task<CheckInResult> CheckInAsync(Guid showId, string qrToken, string gateId, Guid staffId, string idempotencyKey, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<CheckInResult> CheckInAsync(Guid showId, string qrToken, string gateId, Guid staffId, string idempotencyKey, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

showId UUID; qrToken1..4096; gateId1..64; Idempotency-Key1..255.

### Response

200 {result:'Accepted',checkInId,ticketId,checkedInAt};409 {reason:'AlreadyUsed'|'Revoked'};400/401/403.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác minh token và quyền như validate.
2. Bắt đầu transaction.
3. Conditional update ticket Issued của đúng show sang CheckedIn.
4. Ghi checkin unique TicketId với staff/gate/time.
5. Nếu affected0 phân loại AlreadyUsed/Revoked.
6. Commit và trả Accepted.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chưa có check-in endpoint/database; không có chống nhiều scanner.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Unique checkin ticketId, atomic state change; key idempotency riêng lần quét; request lặp cùng key trả cùng result, key khác đã dùng báo AlreadyUsed; test100scanner chỉ1Accepted.

<a id="ADMISSION-003"></a>
## ADMISSION-003 — Thống kê vào cổng

### Ví dụ contract tĩnh

Request GET /api/admission/shows/{showId}/stats: không có request body.

Response thành công minh họa:

~~~json
{
  "success": true,
  "data": {
    "status": "example",
    "resourceId": "11111111-1111-1111-1111-111111111111"
  },
  "errorCode": null,
  "message": null,
  "timestamp": "2026-10-01T12:00:00Z"
}
~~~

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| AUTH_REQUIRED | 401 | Chưa xác thực | Không có phiên/service credential hợp lệ |
| FORBIDDEN | 403 | Không đủ quyền | Sai permission, owner hoặc tenant scope |
| VALIDATION_ERROR | 400/422 | Dữ liệu không hợp lệ | Sai kiểu, thiếu trường, vượt giới hạn hoặc vi phạm rule |
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | CHƯA TRIỂN KHAI |
| HTTP/event/job | GET /api/admission/shows/{showId}/stats |
| Auth | Đề xuất: authenticated và owner/tenant scope trừ khi đặc tả nghiệp vụ nói public. |
| Điểm vào | [AdmissionModuleExtensions.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs:1) — `Task<CheckInStats> GetCheckInStatsAsync(Guid showId, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất) |
| Chữ ký | `Task<CheckInStats> GetCheckInStatsAsync(Guid showId, Guid actorId, CancellationToken ct)` — đề xuất |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

showId uuid; from/to UTC optional hợp lệ.

### Response

200 {showId,issued,checkedIn,remaining,byGate,asOf};401/403/404.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực organizer/show scope.
2. Đếm checkin đã commit theo show/gate/time.
3. Trả total/checkedIn/remaining với thời điểm thống kê.
4. Không coi dữ liệu scan client là lượt vào.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Không có aggregate/report checkin production.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Admission/AdmissionModuleExtensions.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Query chỉ tenant được phép; index showId/checkedInAt; tránh lộ customer PII cho mọi staff; bắt đầu bằng DB aggregate không tạo hệ thống analytics riêng.

## Phụ lục schema DTO/model

Không nhận diện DTO C# trực tiếp cho nhóm này; contract đề xuất nằm ở từng chức năng.
