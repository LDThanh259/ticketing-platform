# Admission

## Chức năng

1. Check-in vé tại cổng (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:121-162`).
2. Cấp bundle, đồng bộ scan offline và xem trạng thái thay đổi vé (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:181-273`).
3. Cấp, liệt kê, thu hồi assignment staff (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:279-535`).
4. Quản lý cổng và tra danh sách nhân viên tổ chức (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:537-720`).

Check-in được xác định bởi bộ ba show, cổng và QR token. Mỗi lần quét online phải có `Idempotency-Key`; cùng key/request được replay response cũ, còn request đang xử lý trả trạng thái retryable để máy quét không ghi nhận vé hai lần. Service kiểm tra cổng còn Active, assignment của nhân viên còn hiệu lực tại thời điểm database, show chưa hủy và token/ticket hợp lệ trước khi ghi lần vào cổng (`production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs:125-193`; `production/backend/src/Modules/Ticketing.Admission/Application/CheckInIdempotencyStore.cs:10-20`; `production/backend/src/Modules/Ticketing.Admission/Application/CheckInAuthorizationService.cs:19-30,56-69`).

## Endpoints

Routes đăng ký tại `production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:35-119`; handler và lỗi tại các dòng nêu dưới. Mọi route check-in/offline yêu cầu đăng nhập; assignment/gate còn yêu cầu policy `PrivilegedMfa`, permission được kiểm tra trong handler (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:40-107, 118-119`).

| Method / path | Handler, mục đích; request → response | Lỗi/ghi nhận |
|---|---|---|
| POST `/api/admission/check-ins` | `CheckInAsync`; JSON `{ShowId,QrToken,GateId}`. Header `Idempotency-Key` là bắt buộc, tối đa 200 ký tự; `X-Scanner-Device-Id` tùy chọn. Thành công trả kết quả do `CheckInService` tạo (outcome/code/message), không trả token QR nguyên văn (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:121-162`; request `production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs:86-87,122-136`). | 401 nếu không có actor. Body thiếu ID/token hoặc idempotency key sai → validation problem; cổng đóng/không thuộc show hoặc nhân viên không được gán → cùng nhóm forbidden; show đã hủy, token/ticket không hợp lệ, vé đã được dùng hoặc key đang xử lý được map thành problem tương ứng. Request trùng đã hoàn tất trả kết quả cũ; đang xử lý có `Retry-After: 2`. Ghi scan-attempt audit (kèm fingerprint/device/IP/correlation, không lưu QR token thô) và metric (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:142-160`; `production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs:129-180`; `production/backend/src/Modules/Ticketing.Admission/Persistence/AdmissionDbContext.cs:118-128`). |
| GET `/api/admission/my-check-in-scopes` | `ListMyCheckInScopesAsync`; không có body; trả `{items}` assignment đang hiệu lực cho actor (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:165-179`). | 401 chưa đăng nhập. Đọc `assignments` + `gates`, lọc chưa revoke, validity window và gate active (`production/backend/src/Modules/Ticketing.Admission/Application/CheckInAssignmentStore.cs:57-72`). |
| POST `/api/admission/offline-check-in-bundles` | `CreateOfflineBundleAsync`; body chọn show và gate để scanner tải trước vé được phép quét; response là bundle có bundle/staff/show/gate/assignment IDs, thời gian cấp-hết hạn và danh sách ticket kèm token version/seat snapshot cần cho queue offline (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:181-203`; entity `production/backend/src/Modules/Ticketing.Admission/Domain/OfflineCheckInBundle.cs:4-25`). | 401 chưa đăng nhập; 400 body/scope không hợp lệ; 403 nhân viên không được gán vào show/gate; 503 nếu QR verification/signing keys không sẵn sàng. Lưu bundle và danh sách vé để scanner xác thực/quét offline trong thời gian được cấp. |
| GET `/api/admission/offline-check-in-bundles/{bundleId}/ticket-changes` | `GetOfflineTicketChangesAsync`; path bundle; trả `{changes}` (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:238-250`). | 401; 404 `OFFLINE_BUNDLE_NOT_FOUND`. Đọc thay đổi vé qua service. |
| POST `/api/admission/offline-check-ins/sync` | `SyncOfflineCheckInsAsync`; body có `BundleId` và 1–100 scan events do scanner queue tích lũy; mỗi event mang ticket/event ID, scan time, token fingerprint và device/clock metadata. Trả `{items}` với kết quả xử lý tương ứng cho từng event (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:205-236`; entity fields `production/backend/src/Modules/Ticketing.Admission/Domain/OfflineCheckInBundle.cs:28-46`). | 401 chưa đăng nhập; 400 nếu thiếu bundle hoặc số event ngoài 1..100. Sync service đối chiếu bundle/assignment/token, chống replay và ghi event; thứ tự event đến server có thể khác thứ tự quét nên reconciliation chọn kết quả theo scan time (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:205-236`; persistence event ở `production/backend/src/Modules/Ticketing.Admission/Domain/OfflineCheckInBundle.cs:28-46`). |
| POST `/api/admission/offline-check-ins/status` | `GetOfflineCheckInStatusesAsync`; body `eventIds` 1..100; trả `{items,serverNow}` (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:252-273`). | 401/400; chỉ trả event của actor với outcome Accepted/Conflict. Read-only. |
| POST `/api/admission/internal/assignments` | `GrantAssignmentAsync`; request chỉ định nhân viên, show, gate, organization, permission và khoảng hiệu lực; trả assignment được cấp để caller có ID/trạng thái quản lý (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:279-448`; request/store `production/backend/src/Modules/Ticketing.Admission/Application/CheckInAssignmentStore.cs:8,103`). | `PrivilegedMfa`, org permission và quyền trên show/gate. Lỗi validation/conflict/forbidden trả từ handler; nếu đã có assignment phù hợp service xử lý theo quy tắc idempotent. INSERT/UPDATE assignment và audit trong transaction; revoke hoặc hết validity làm mất quyền quét (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:279-448,785-887`; `production/backend/src/Modules/Ticketing.Admission/Application/CheckInAssignmentStore.cs:57-72,103`). |
| GET `/api/admission/internal/assignments` | `ListAssignmentsAsync`; query `showId`; trả assignments của show/org (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:76,507-535`). | `PrivilegedMfa`; kiểm tra quyền, org/show trước khi đọc. |
| POST `/api/admission/internal/assignments/{assignmentId}/revoke` | `RevokeAssignmentAsync`; path assignment ID; thu hồi assignment (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:80,449-483`). | `PrivilegedMfa`, permission + org scope; 404 `ASSIGNMENT_NOT_FOUND`; transaction + audit (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:459-483`). |
| POST `/api/admission/internal/shows/{showId}/gates` | `CreateGateAsync`; `CreateGateRequest`; tạo gate (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:89,564-635`). | `PrivilegedMfa`, org/show permission; conflict/validation; audit + transaction (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:550-635`). |
| GET `/api/admission/internal/organizations/members` | `ListOrganizationStaffAsync`; trả `{items}` active staff (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:93,537-548`). | `PrivilegedMfa` và quyền provisioning org. Read-only. |
| GET `/api/admission/internal/shows/{showId}/gates` | `ListGatesAsync`; path show; trả gates (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:97,637-653`). | `PrivilegedMfa`; org/show authorization. |
| POST `/api/admission/internal/gates/{gateId}/deactivate` | `DeactivateGateAsync`; path gate; đặt status Inactive (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:101,655-661`). | `PrivilegedMfa`; 404 nếu gate vắng/ngoài org scope; transaction + audit (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:675-720`). |
| POST `/api/admission/internal/gates/{gateId}/activate` | `ActivateGateAsync`; path gate; đặt status Active (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:105,663-669`). | `PrivilegedMfa`; 404 nếu gate vắng/ngoài org scope; transaction + audit (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:675-720`). |

## Luồng và persistence

`MapAdmissionEndpoints` trích user ID/headers/body và gọi application service. Online scan: `CheckInService.ExecuteAsync` mở UoW, enlist `AdmissionDbContext`, khóa dòng gate để tránh deactivate chen giữa lượt scan, kiểm tra gate/assignment/show, xác thực QR và trạng thái ticket; khi accepted insert `check_ins` cùng idempotency response. Sau đó endpoint ghi `scan_attempts`/metrics để điều tra request (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:121-162`; `production/backend/src/Modules/Ticketing.Admission/Application/CheckInService.cs:125-193`). Assignment dùng `CheckInAssignmentStore`; gate dùng `GateStore`. Các thao tác provisioning bắt đầu transaction, ghi thay đổi domain và audit trước commit; helper rollback được dùng trên nhánh lỗi (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:279-483,785-887`; `production/backend/src/Modules/Ticketing.Admission/Application/GateStore.cs:46-63`).

## Schema liên quan

Schema dưới đây là trạng thái hiện hành suy ra từ EF mapping và migration snapshot, không phải kết quả truy vấn một database đang chạy. Dấu ? nghĩa là nullable; PK/FK/unique/check/index được tách riêng để thấy cấu trúc từng bảng (production/backend/src/Modules/Ticketing.Admission/Persistence/AdmissionDbContext.cs:25-265).

| Bảng | Cột và kiểu lưu | PK, quan hệ và ràng buộc |
|---|---|---|
| **check_ins** | Id, TicketId, ShowId, GateId, StaffUserId UUID; SeatLabel varchar(32)?, SectionId UUID?; Outcome varchar(32); CheckedInAt timestamptz; CorrelationId varchar(64)?; SourceEventId UUID? | PK Id; unique TicketId; FK TicketId tới Ticketing và GateId tới gates; index (ShowId,GateId,CheckedInAt), (StaffUserId,CheckedInAt) (AdmissionDbContext.cs:57-95). |
| **check_in_idempotency_records** | Id, StaffUserId, ShowId UUID; Scope varchar(64); KeyHash, Fingerprint varchar(64); Status varchar(32); StatusCode integer?; ResponseBody text?; CreatedAt, CompletedAt timestamptz? | PK Id; unique (Scope,StaffUserId,ShowId,KeyHash); index (Status,CompletedAt) (AdmissionDbContext.cs:97-115). |
| **scan_attempts** | Id, ShowId, GateId, StaffUserId UUID; TicketId UUID?; Outcome varchar(40); TokenFingerprint varchar(64); DeviceId varchar(128)?; ClientIp varchar(64)?; CorrelationId varchar(64)?; AttemptedAt timestamptz | PK Id; index (TicketId,AttemptedAt) và AttemptedAt; lưu fingerprint, không lưu QR thô (AdmissionDbContext.cs:118-128). |
| **check_in_assignments** | Id, StaffUserId, ShowId, GateId, OrganizationId, GrantedBy UUID; Permission varchar(64); ValidFrom, ValidUntil?, RevokedAt?, CreatedAt, UpdatedAt timestamptz | PK Id; FK gate; unique có điều kiện cho assignment active theo staff/show/gate; index org/show (AdmissionDbContext.cs:133-160). |
| **gates** | Id, ShowId, CreatedBy UUID; Code varchar(64); Name varchar(128); Status varchar(32); CreatedAt, UpdatedAt timestamptz | PK Id; unique (ShowId,Code); show/status index; ShowId là ID tham chiếu Catalog (AdmissionDbContext.cs:161-180). |
| **offline_check_in_bundles** | Id, StaffUserId, ShowId, GateId, AssignmentId UUID; AssignmentValidFrom, IssuedAt, ExpiresAt timestamptz; AssignmentValidUntil timestamptz? | PK bundle ID; composite FK (GateId,ShowId) tới gate; index (StaffUserId,ExpiresAt) (AdmissionDbContext.cs:185-200). |
| **offline_check_in_bundle_tickets** | UUID BundleId, TicketId; TokenVersion int; SeatLabel varchar(32)?, section UUID? | PK (BundleId,TicketId); bundle FK CASCADE; ticket FK RESTRICT; index TicketId (AdmissionDbContext.cs:202-217). |
| **offline_check_in_events** | Id, BundleId, TicketId, StaffUserId, ShowId, GateId UUID; ScannedAt, SyncedAt timestamptz; CheckedInAt timestamptz?; Fingerprint varchar(64); Outcome varchar(32); DeviceId varchar(128)?; ClockSkewSeconds integer; AssignmentWindowViolation, TicketRevokedAtSync bool; ConflictWithEventId UUID? | PK event ID; FKs bundle/ticket/gate RESTRICT; index (TicketId,ScannedAt) (AdmissionDbContext.cs:219-247). |
| **offline_revoked_admissions** | OfflineEventId, TicketId, ShowId, GateId, StaffUserId UUID; ScannedAt, SyncedAt, RevokedAt? timestamptz | PK đồng thời FK tới offline event, CASCADE; index (ShowId,SyncedAt), (TicketId,SyncedAt) (AdmissionDbContext.cs:249-265). |
| **admission_rate_limit_counters** | Policy, Scope, KeyHash text NOT NULL; WindowStartUnixMilliseconds bigint NOT NULL; Count integer NOT NULL | PK ghép (Policy,Scope,KeyHash,WindowStartUnixMilliseconds); check Count > 0; index WindowStartUnixMilliseconds. Đây là bộ đếm cửa sổ rate limit, không phải lịch sử check-in (20261020100000_AddSharedAdmissionRateLimits.cs:14-26). |

Quan hệ chính: gate được assignment, bundle và event tham chiếu; bundle có danh sách ticket và event sync; offline event có thể có một bản ghi revoked. TicketId/ShowId là ID liên module; chỉ các FK được liệt kê ở trên là quan hệ vật lý trong mapping (AdmissionDbContext.cs:79-95,152-159).

### Sơ đồ quan hệ bảng

```mermaid
erDiagram
    GATES ||--o{ CHECK_INS : gate_id_show_id
    GATES ||--o{ CHECK_IN_ASSIGNMENTS : gate_id_show_id
    GATES ||--o{ OFFLINE_CHECK_IN_BUNDLES : gate_id_show_id
    OFFLINE_CHECK_IN_BUNDLES ||--o{ OFFLINE_CHECK_IN_BUNDLE_TICKETS : bundle_id
    OFFLINE_CHECK_IN_BUNDLES ||--o{ OFFLINE_CHECK_IN_EVENTS : bundle_id
    OFFLINE_CHECK_IN_EVENTS ||--o| OFFLINE_REVOKED_ADMISSIONS : offline_event_id
    TICKETS ||--o{ CHECK_INS : ticket_id
    TICKETS ||--o{ OFFLINE_CHECK_IN_EVENTS : ticket_id
    GATES ||--o{ OFFLINE_CHECK_IN_EVENTS : gate_id_show_id
    GATES {
        uuid id PK
        uuid show_id
        string code
        string status
    }
    CHECK_INS {
        uuid id PK
        uuid ticket_id FK
        uuid gate_id FK
        uuid show_id
        timestamptz checked_in_at
    }
    CHECK_IN_ASSIGNMENTS {
        uuid id PK
        uuid gate_id FK
        uuid staff_user_id
        uuid show_id
        timestamptz valid_from
    }
    OFFLINE_CHECK_IN_BUNDLES {
        uuid id PK
        uuid gate_id FK
        uuid assignment_id
        timestamptz expires_at
    }
    OFFLINE_CHECK_IN_BUNDLE_TICKETS {
        uuid bundle_id PK
        uuid ticket_id PK
        int token_version
    }
    OFFLINE_CHECK_IN_EVENTS {
        uuid id PK
        uuid bundle_id FK
        uuid ticket_id
        string outcome
        timestamptz scanned_at
    }
    OFFLINE_REVOKED_ADMISSIONS {
        uuid offline_event_id PK
        uuid ticket_id
        timestamptz revoked_at
    }
    ADMISSION_RATE_LIMIT_COUNTERS {
        string policy PK
        string scope PK
        string key_hash PK
        bigint window_start_unix_milliseconds PK
        int count
    }
```

ERD vẽ FK nội bộ và FK tới bảng `tickets` do Ticketing sở hữu; các bảng idempotency/scan audit là bảng độc lập. `show_id`, `staff_user_id`, `ticket_id` (trong các bảng không có mũi tên FK) là ID tham chiếu liên module. Danh sách cột đầy đủ ở bảng schema phía trên.

### Diễn biến schema qua migrations

| Mốc | Thay đổi cấu trúc |
|---|---|
| Khởi tạo | **Trước:** chưa có schema Admission. **Sau:** tạo assignments, idempotency records, check_ins với unique TicketId, các index truy vấn và check constraint outcome (20261002120000_InitialAdmissionSchema.cs:28-148). |
| Gates | **Trước:** check-in/assignment chưa liên kết cổng có quản lý. **Sau:** tạo gates với unique (ShowId,Code), rồi thêm composite FK (GateId,ShowId) từ check_ins/assignments tới gate tương ứng (20261002154325_AddAdmissionGates.cs:29-86; 20261002154326_AddCheckInGateForeignKeys.cs:32-67). |
| Quét offline | **Trước:** chưa có bundle và event đồng bộ offline, check_ins chưa lưu source event. **Sau:** thêm SourceEventId; tạo offline_check_in_bundles, bundle_tickets, events với FK/index phục vụ tải trước vé và sync sau (20261011003404_AddOfflineAdmissionCheckIns.cs:14-134). |
| Audit và assignment active | **Trước:** chưa ghi từng lần scan lỗi và có thể tồn tại nhiều assignment active trùng khóa nghiệp vụ. **Sau:** thêm DeviceId vào offline event, tạo scan_attempts; đổi unique assignment thành partial unique chỉ cho trạng thái active (20261011012255_AddScanAttemptAuditAndActiveAssignmentConstraint.cs:28-74). |
| Assignment window/revocation | **Trước:** offline bundle/event chưa lưu đầy đủ cửa sổ hiệu lực và dấu hiệu kiểm tra khi sync. **Sau:** thêm các cột hiệu lực/audit vào assignment, bundle, event; tạo offline_revoked_admissions để lưu vé bị revoke tại lúc sync (20261011023049_AddOfflineAdmissionAuditAndAssignmentWindow.cs:14-97). |
| Shared rate limiting | **Trước:** chưa có bộ đếm dùng chung giữa các API instance. **Sau:** tạo admission_rate_limit_counters với composite PK policy/scope/hash/window, check Count > 0 và index window start (20261020100000_AddSharedAdmissionRateLimits.cs:14-26). |

Đây là lịch sử migration trong source; schema hiện hành của bảng nghiệp vụ nằm ở AdmissionDbContext.cs/snapshot; bảng bộ đếm tạo bằng SQL migration riêng và được liệt kê ở trên. Không thể xác nhận migration đã chạy ở môi trường triển khai (20261020100000_AddSharedAdmissionRateLimits.cs:14-32).

## Thay đổi dữ liệu, transaction, side effect

- Accepted check-in INSERTs một `check_ins` row (ticket, show, gate, staff, seat snapshot, outcome Accepted, DB time, correlation ID, optional offline source event) và complete idempotency record trong cùng UoW. Unique TicketId ngăn cùng vé được nhận lần hai. Request audit ghi riêng sau khi service trả kết quả, gồm fingerprint QR chứ không lưu QR đầy đủ; metric/IP/device/correlation logging là side effect telemetry (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:142-160`; `production/backend/src/Modules/Ticketing.Admission/Persistence/AdmissionDbContext.cs:57-89,97-128`; `production/backend/src/Modules/Ticketing.Admission/Domain/CheckIn.cs:24-62`).
- Offline bundle/sync ghi qua services; status GET không ghi (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:181-273`).
- Rate-limit middleware của check-in/offline API INSERT/UPSERT counter theo policy, scope, hash của actor/IP và cửa sổ thời gian; worker dọn cửa sổ cũ theo lô. Các bộ đếm này độc lập với transaction của nghiệp vụ check-in và không lưu IP/actor dạng thô trong `KeyHash` (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionRateLimiter.cs:130-160`; `production/backend/src/Modules/Ticketing.Admission/Api/PostgresAdmissionRateLimitStore.cs:12-72`; `production/backend/src/Modules/Ticketing.Admission/Infrastructure/Workers/AdmissionRateLimitCleanupWorker.cs:20-44`).
- Provisioning grant/revoke và gate create/activate/deactivate INSERT hoặc UPDATE assignment/gate fields (validity, permission, revoked/status, actor/updated time) và audit. `CreateGateAsync` dùng `BeginAtomicAsync`/`WriteAuditAndCommitAsync`; helper rollback được khai báo cùng file. Transaction được mở trước ghi và rollback khi validation/conflict/exception xảy ra (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:449-483,550-635,675-720,785-887`).
- Offline QR bundle có thể thất bại nếu signing keys không cấu hình; không xác minh key runtime (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:192-202`).

## Chưa rõ

- Một số error response phụ thuộc `CheckInService`/global exception mapping; báo cáo chỉ nêu status/body khi endpoint có nhánh xử lý trực tiếp (`production/backend/src/Modules/Ticketing.Admission/Api/AdmissionEndpoints.cs:121-162,279-504,655-720`).


