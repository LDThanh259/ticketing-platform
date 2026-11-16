# UC15-01 — Quét QR và ghi nhận check-in trực tuyến

## 1. Tóm tắt chức năng

Nhân viên được phân công quét QR để xác nhận vé tại gate của một show. API yêu cầu đăng nhập, giới hạn tốc độ và Idempotency-Key; trong một transaction, nó kiểm tra gate, assignment, show, QR, khóa vé và chống check-in lặp bằng unique constraint. Kết quả accepted được ghi vào check_ins cùng response idempotency để retry cùng payload có thể nhận lại response gốc. Dấu vết scan_attempts được ghi riêng sau xử lý và lỗi ghi dấu vết không đảo ngược quyết định check-in đã commit.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC15-01 |
| UC Name | Quét QR và ghi nhận check-in trực tuyến |
| Description | Xác minh QR của vé và ghi nhận một lần check-in accepted tại gate. |
| Actor(s) | Nhân viên Admission đã đăng nhập và được gán quyền check-in cho show/gate. |
| Priority | Must have |
| Trigger | POST /api/admission/check-ins |
| Pre-Condition(s) | - Actor authenticated.<br>- Body có showId, gateId, qrToken; header Idempotency-Key bắt buộc, tối đa 200 ký tự.<br>- Gate active; assignment của actor đang hiệu lực; show không cancelled. |
| Post-Condition(s) | - Thành công: một check_ins accepted và idempotency response được commit.<br>- Scan attempt được ghi best-effort trong luồng hậu xử lý. |
| Basic Flow | 1. Client gửi QR, show/gate, Idempotency-Key và tùy chọn scanner device ID.<br>2. API bắt đầu cross-module transaction, lấy DB clock, khóa gate FOR SHARE và kiểm tra gate active.<br>3. Kiểm tra assignment actor/show/gate còn hạn, show schedule và trạng thái show.<br>4. Đặt advisory transaction lock theo scope/actor/show/hash key; replay response nếu key và payload trùng.<br>5. Xác minh issuer/audience/signature/expiry QR; khóa ticket FOR UPDATE.<br>6. Kiểm tra show, revoked/token version và check-in đã tồn tại.<br>7. INSERT check_ins accepted, hoàn tất idempotency record, commit và trả 200.<br>8. Ghi scan_attempts riêng theo best-effort. |
| Alternative Flow | - Cùng key và fingerprint đã hoàn tất: replay status/body đã lưu.<br>- Cùng key đang xử lý: 409 IDEMPOTENCY_IN_PROGRESS, Retry-After 2.<br>- Vé đã check-in: 409 TICKET_ALREADY_USED kèm firstCheckedInAt.<br>- Cùng key nhưng payload khác: 409 IDEMPOTENCY_KEY_REUSED. |
| Exception Flow | - Thiếu auth: 401; validation/header lỗi: 400.<br>- Không có assignment/gate permission: 403 CHECKIN_FORBIDDEN.<br>- QR sai/hết hạn/sai show: 422 INVALID_TOKEN/EXPIRED_TOKEN/WRONG_SHOW.<br>- Ticket revoked hoặc show cancelled: 409 TICKET_REVOKED/SHOW_CANCELLED.<br>- Khóa verify QR không khả dụng: 503 QR_KEYS_UNAVAILABLE; transaction rollback để reservation không bị kẹt.<br>- Rate limit có thể trả 429; lỗi DB rollback. |
| Business Rule(s) | - QR token và raw Idempotency-Key không lưu; chỉ lưu hash/fingerprint.<br>- Ticket được khóa FOR UPDATE trước khi kiểm tra/ghi nhận; chỉ một check_in cho mỗi ticket.<br>- Gate được khóa FOR SHARE và phải thuộc đúng show, active.<br>- Assignment phải có permission admission.checkin.execute, chưa revoke và nằm trong khoảng hiệu lực theo DB clock.<br>- check_ins chỉ chứa accepted; scan_attempts là log chẩn đoán tách biệt.<br>- Không ghi thêm audit_logs vì check_ins là dấu vết nghiệp vụ check-in. |
| Non-Functional Requirement | - Transaction PostgreSQL bao idempotency reservation, quyết định vé và check-in.<br>- Advisory transaction lock phối hợp retry cùng key; unique index vé là hàng rào chống race.<br>- Có rate limit; scan audit chạy tách biệt, lỗi audit không rollback quyết định đã commit. |

## 3. Sequence diagram

![UC15-01 — Quét QR và ghi nhận check-in trực tuyến](../diagrams/sequence/by-usecase/seq-UC15-01.png)

File chỉnh sửa: [seq-UC15-01.drawio](../diagrams/sequence/by-usecase/seq-UC15-01.drawio).

## 4. Bảng dữ liệu liên quan

### public.gates

Đọc gate và khóa FOR SHARE theo ID + ShowId; chỉ các cột sau được chọn trong câu lệnh lock.

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID gate | PK |
| ShowId | uuid | Show sở hữu | NOT NULL |
| Status | varchar(32) | Gate phải Active | NOT NULL |

### public.check_in_assignments

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID assignment | PK |
| StaffUserId | uuid | Actor được gán | NOT NULL; loose ID |
| ShowId | uuid | Show | NOT NULL |
| GateId | uuid | Gate | NOT NULL |
| OrganizationId | uuid | Organization cấp quyền | NOT NULL |
| Permission | varchar(64) | Phải là admission.checkin.execute | NOT NULL |
| ValidFrom | timestamptz | Bắt đầu hiệu lực | NOT NULL |
| ValidUntil | timestamptz NULL | Hết hiệu lực | NULL |
| RevokedAt | timestamptz NULL | Thời điểm revoke | NULL |
| GrantedBy | uuid | Người cấp | NOT NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| UpdatedAt | timestamptz | Sửa lúc | NOT NULL |

### public.tickets — cột được đọc và khóa FOR UPDATE

| Tên cột | Kiểu dữ liệu | Mô tả |
|---|---|---|
| Id | uuid | ID vé |
| ShowId | uuid | Dùng đối chiếu show request |
| Status | varchar(32) | Trạng thái vé |
| TokenVersion | integer | Đối chiếu version token |
| SeatLabel | varchar(32) NULL | Snapshot ghế |
| SectionId | uuid NULL | Section vé |
| RevokedAt | timestamptz NULL | Kiểm tra vé bị thu hồi |
| EventName | varchar(300) NULL | Snapshot trả response |
| ShowStartAt | timestamptz NULL | Snapshot trả response |
| VenueName | varchar(200) NULL | Snapshot trả response |

Ticket được đọc bằng raw SELECT FOR UPDATE, không nạp full entity. CheckIn có FK TicketId → tickets.Id, RESTRICT.

### public.check_ins

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID check-in | PK |
| TicketId | uuid | Vé đã dùng | NOT NULL; UNIQUE; FK → tickets.Id, RESTRICT |
| ShowId | uuid | Show | NOT NULL; loose ID cross-module |
| GateId | uuid | Gate | NOT NULL; composite FK (GateId, ShowId) → gates(Id, ShowId), RESTRICT |
| StaffUserId | uuid | Actor quét | NOT NULL; loose ID |
| SeatLabel | varchar(32) NULL | Ghế snapshot | NULL |
| SectionId | uuid NULL | Section snapshot | NULL |
| Outcome | varchar(32) | Kết quả | NOT NULL; enum dạng chuỗi |
| CheckedInAt | timestamptz | Thời điểm check-in | NOT NULL |
| CorrelationId | varchar(64) NULL | Trace/correlation | NULL |
| SourceEventId | uuid NULL | Event nguồn | NULL |

Index (ShowId, GateId, CheckedInAt) và (StaffUserId, CheckedInAt). Bảng chỉ ghi accepted nên unique TicketId ngăn check-in hai lần.

### public.check_in_idempotency_records

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID record | PK |
| Scope | varchar(64) | Scope checkins:create | NOT NULL |
| StaffUserId | uuid | Actor trong scope key | NOT NULL |
| ShowId | uuid | Show trong scope key | NOT NULL |
| KeyHash | varchar(64) | SHA-256 của key | NOT NULL; không lưu raw key |
| Fingerprint | varchar(64) | Hash payload chuẩn hóa | NOT NULL |
| Status | varchar(32) | InProgress/Completed | NOT NULL; enum dạng chuỗi |
| StatusCode | integer NULL | HTTP status response gốc | NULL |
| ResponseBody | text NULL | JSON response replay | NULL |
| CreatedAt | timestamptz | Tạo lúc | NOT NULL |
| CompletedAt | timestamptz NULL | Hoàn tất | NULL |

Unique (Scope, StaffUserId, ShowId, KeyHash); index (Status, CompletedAt). SQL raw store đọc/ghi toàn bộ cột cần thiết.

### public.scan_attempts

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID scan attempt | PK |
| ShowId | uuid | Show | NOT NULL |
| GateId | uuid | Gate | NOT NULL |
| StaffUserId | uuid | Actor | NOT NULL |
| TicketId | uuid NULL | Vé nếu đã xác định | NULL |
| Outcome | varchar(40) | Kết quả xử lý | NOT NULL |
| TokenFingerprint | varchar(64) | Fingerprint token | NOT NULL; không lưu QR raw |
| DeviceId | varchar(128) NULL | Scanner device | NULL |
| ClientIp | varchar(64) NULL | IP client | NULL |
| CorrelationId | varchar(64) NULL | Trace ID | NULL |
| AttemptedAt | timestamptz | Thời điểm scan | NOT NULL |

Index (TicketId, AttemptedAt), index AttemptedAt. Ghi sau quyết định check-in bằng service riêng; lỗi được bắt/log và không undo transaction check-in.

## 5. Mapping hành động người dùng và database

### 5.1 Quét QR → POST /api/admission/check-ins

- Handler: AdmissionEndpoints.CheckInAsync → CheckInService.ExecuteAsync.
- Access: authenticated; rate limit admission-checkin; không yêu cầu PrivilegedMfa tại endpoint này. Actor lấy từ current user context.
- Request: body { showId, gateId, qrToken }; header Idempotency-Key (bắt buộc, dài tối đa 200); tùy chọn X-Scanner-Device-Id.
- Bước kiểm tra: lấy DB time; SELECT gate theo ID/show FOR SHARE; xác thực assignment đang active/đúng permission/đúng cửa sổ; kiểm tra show schedule; kiểm tra reservation idempotency.
- Idempotency: advisory transaction lock dùng scope + staff + show + SHA-256(key); đọc record theo scope/staff/show/key hash. Cùng payload completed thì replay body/status; khác fingerprint trả 409; InProgress trả 409 và Retry-After 2. Nếu mới, INSERT record InProgress.
- QR/ticket: xác minh cấu trúc, issuer, audience, signature, expiry; SELECT các cột ticket đã liệt kê WHERE Id=@id FOR UPDATE. Đọc check_ins theo ticket; nếu chưa dùng thì INSERT Accepted snapshot, UPDATE idempotency record thành Completed với status/body/time và commit.
- Response 200: ticketId, showId, gateId, seatLabel, sectionId, checkedInAt, status=accepted, eventName, showStartAt, venueName.
- Lỗi: 400 VALIDATION_ERROR; 401 UNAUTHENTICATED; 403 CHECKIN_FORBIDDEN; 409 IDEMPOTENCY_KEY_REUSED/IDEMPOTENCY_IN_PROGRESS/TICKET_ALREADY_USED/TICKET_REVOKED/SHOW_CANCELLED; 422 INVALID_TOKEN/EXPIRED_TOKEN/WRONG_SHOW; 503 QR_KEYS_UNAVAILABLE. Gate/show/assignment failures giữ status/code do endpoint hiện hành ánh xạ.
- Transaction/lock/rollback: cross-module unit of work bao gate lock, assignment read, idempotency, ticket FOR UPDATE, check-in insert và response completion. Lỗi trước commit rollback cả reservation; unique ticket index bảo vệ race.
- Ghi chẩn đoán hậu xử lý: INSERT scan_attempts riêng sau response; best-effort, lỗi không đổi HTTP decision đã commit. Không ghi audit_logs.
