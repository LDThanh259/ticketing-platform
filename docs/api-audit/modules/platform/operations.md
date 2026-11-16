# Shared API — Operations

## Chức năng

1. Health/live/version/readiness/outbox operational probes (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:8-47`).
2. Outbox demo event submit, backlog/quarantine inspection, replay/dismiss/action list (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:11-180`).
3. Duplicate object utility (`production/backend/src/Ticketing.Api/Controllers/ObjectsController.cs:10-50`).

Health endpoints distinguish process liveness (the host is responding) from readiness (registered dependencies are healthy). The outbox probe exposes the dedicated worker-ready check. Outbox operations inspect and control queued integration events: replay resets a quarantined message so the worker can retry; dismiss stops retries and records why an operator closed it. Object duplication is a dispatcher that selects a module-specific duplicator by `objectType`, so copied columns/relations are determined by that implementation (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:15-51`; `production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:38-180`; `production/backend/src/Ticketing.Api/Controllers/ObjectsController.cs:28-50`).

## Endpoints

### Health (`/health`)

| Method / path | Handler; response | Access, side effect/error |
|---|---|---|
| GET `/health/live` | `Live`; returns API envelope `{status:"live"}` when host can answer (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:15-16`). | Process-level response; no dependency probe or DB mutation. |
| GET `/health/version` | `Version`; returns `{gitSha}` from `GIT_SHA`, or `"unknown"` if not configured (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:18-22`). | Read-only build metadata. |
| GET `/health/ready` | `Ready`; runs health checks tagged `readiness`; returns `{status:"ready"}` only when healthy (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:24-35`). | Returns 503 problem if a required dependency is unhealthy. No mutation. |
| GET `/health/outbox` | `Outbox`; checks `outbox-worker-ready` and returns status plus each named check's status/description (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:37-51`). | 200 healthy or 503 otherwise; read-only diagnostic. Sensitive route policy depends on controller/global host configuration. |

`HealthController` không khai báo authorization attribute (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:6-8`); global/fallback policy của host không được xác minh ở đây. `ready` và `outbox` trả 503 khi health check tương ứng không healthy (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:22-47`).

### Outbox (`/api/v1/outbox`)

| Method / path | Handler; request → response | Access, errors and writes |
|---|---|---|
| POST `/api/v1/outbox/events` | `WriteFakeEvent`; `{AggregateType?,AggregateId?,EventType,Payload?}` → 202 `{queued:true}` (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:38-98,174-180`). | Controller requires `PrivilegedMfa`. Only Development + `Outbox:DemoEvents:Enabled`; otherwise 404. EventType must be `demo.*` with allowed characters/≤200 chars (400); writes audit then inserts into outbox. |
| GET `/api/v1/outbox/backlog` | `GetBacklog`; no query/body → `{backlog:count}` (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:102-114`). | `PrivilegedMfa`; read-only count. |
| GET `/api/v1/outbox/quarantine` | `ListQuarantined`; query `take=50,skip=0` → `{items,take,skip}` (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:116-125`). | `PrivilegedMfa`; take clamped 1..100 and skip ≥0; read-only. |
| POST `/api/v1/outbox/quarantine/{id}/replay` | `ReplayQuarantined`; `{Reason}` → 202 `{id,queued:true}` (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:127-135,169-171`). | `PrivilegedMfa`; 400 blank/over-1000-char reason, 404 unless message is quarantined and active; transaction resets retry state and records admin action. |
| POST `/api/v1/outbox/quarantine/{id}/dismiss` | `DismissQuarantined`; `{Reason}` → 200 `{id,dismissed:true}` (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:138-146,169-171`). | Same auth/reason validation; 404 unless message is quarantined and active; transaction marks dismissed and records action. |
| GET `/api/v1/outbox/quarantine/{id}/actions` | `GetAdminActions`; no body → `{id,items}` (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:149-152`). | `PrivilegedMfa`; read-only; unknown IDs return an empty action list rather than a message-specific 404. |

### Objects

| Method / path | Handler; request → response | Permission/effect |
|---|---|---|
| POST `/api/objects/{objectType}/{id}/duplicate` | `Duplicate`; path `objectType` selects supported entity type and `id` selects source; no body. Returns `{objectType,id}` for the newly created copy (`production/backend/src/Ticketing.Api/Controllers/ObjectsController.cs:28-50`). | `[Authorize]`; 401 without actor, 403 without organization context or the permission required by that duplicator, 404 if no duplicator registered. Selected `IObjectDuplicator` performs entity-specific INSERTs; exact copied fields/relations vary by type. |

## Luồng xử lý, schema, thay đổi

Health routes call host health-check service and format a small JSON envelope; they do not mutate application data (`production/backend/src/Ticketing.Api/Controllers/HealthController.cs:15-51`). Outbox controller calls `IOutboxRepository`; PostgreSQL implementation reads/writes `outbox_messages`, and replay/dismiss updates that row plus `outbox_admin_actions` history (`production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:88-102,356-434,705-850`). Business callers can enqueue using their own connection/transaction so message creation can commit with business data; worker broker publication is asynchronous and not atomic with broker acknowledgement (`production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:42-56,482-503`; `production/backend/src/Ticketing.Api/OutboxWorker.cs:77-110`). Demo-event insertion is available only under the Development/config gate and uses the repository standalone connection after its audit call (`production/backend/src/Ticketing.Api/Controllers/OutboxController.cs:55-75`).

Objects endpoint resolves exactly one `IObjectDuplicator` by case-insensitive type, then passes source ID, actor ID and organization ID; the implementation chooses the aggregate/table and transaction (`production/backend/src/Ticketing.Api/Controllers/ObjectsController.cs:29-46`). No single table or rollback boundary can be attributed to this dispatch endpoint.

### Database schema

The shared API bootstraps these PostgreSQL tables with idempotent DDL in Program.cs. This is startup schema initialization, not an EF migration history (production/backend/src/Ticketing.Api/Program.cs:1112-1181).

| Bảng | Cột và kiểu dữ liệu | Khóa, index, ý nghĩa |
|---|---|---|
| **outbox_messages** | id uuid PK; aggregate_type, aggregate_id, event_type text NOT NULL; payload_json jsonb NOT NULL; occurred_at timestamptz NOT NULL default now(); published_at timestamptz?; attempts integer NOT NULL default 0; next_attempt_at timestamptz NOT NULL default now(); lease_until timestamptz?; last_error text?; quarantined_at timestamptz?; quarantine_reason text?; correlation_id text?; dismissed_at timestamptz? | Partial index cho message pending/đến hạn, pending đang hoạt động, message cũ nhất, quarantine và dọn message đã publish. Không khai báo FK/check (Program.cs:1112-1155). |
| **outbox_admin_actions** | id uuid PK; message_id uuid NOT NULL; action text CHECK chỉ replay/dismiss; actor, reason text NOT NULL; at timestamptz NOT NULL default now() | Index (message_id,at DESC); message_id không có FK khai báo (Program.cs:1157-1166). |
| **inbox_messages** | consumer, message_id text PK ghép; processed_at timestamptz? default now(); result_hash text?; lease_until timestamptz?; claim_token uuid? | Lưu trạng thái idempotency/lease cho consumer; startup DDL bổ sung cột còn thiếu cho DB cũ (Program.cs:1168-1180). |

Relations: outbox_admin_actions.message_id is an audit reference, not enforced FK. inbox_messages uses consumer+message_id as deduplication key. Outbox message is inserted with business data using caller connection/transaction when available; replay/dismiss updates message plus audit action in one transaction (OutboxRepository.cs:42-56,778-850).

### Sơ đồ các bảng vận hành

```mermaid
erDiagram
    OUTBOX_MESSAGES {
        uuid id PK
        string event_type
        jsonb payload_json
        timestamptz occurred_at
        timestamptz published_at
        int attempts
        timestamptz next_attempt_at
        timestamptz lease_until
        timestamptz quarantined_at
        timestamptz dismissed_at
    }
    OUTBOX_ADMIN_ACTIONS {
        uuid id PK
        uuid message_id
        string action
        string actor
        string reason
        timestamptz at
    }
    INBOX_MESSAGES {
        string consumer PK
        string message_id PK
        timestamptz processed_at
        string result_hash
        timestamptz lease_until
        uuid claim_token
    }
```

`outbox_admin_actions.message_id` tham chiếu logic tới message để lưu lịch sử thao tác, không có FK SQL. `inbox_messages` độc lập, dùng khóa ghép `(consumer,message_id)` để chống nhận lặp. Kiểu/cột/index đã được liệt kê đầy đủ trong bảng schema phía trên.

### Diễn biến cấu trúc database

| Trước → sau | Thay đổi |
|---|---|
| Chưa có bảng vận hành → host khởi động | Tạo `outbox_messages`, `outbox_admin_actions`, `inbox_messages` và index nếu chưa tồn tại. |
| inbox schema cũ thiếu cột → schema có lease/idempotency metadata | `ALTER TABLE inbox_messages ADD COLUMN IF NOT EXISTS` cho `result_hash`, `lease_until`, `claim_token`; dữ liệu cũ được giữ nguyên. |
| Bảng đã có cấu trúc → chạy retention | Không đổi cột/index; xóa theo lô các message đã publish trước cutoff theo cấu hình retention. |

Các câu lệnh DDL và ALTER tương ứng: production/backend/src/Ticketing.Api/Program.cs:1112-1181. Không thấy lịch migration riêng cho các shared API tables trong source đã kiểm tra.

### Thay đổi dữ liệu qua API và worker

| Luồng | Thay đổi DB | Điều kiện/transaction |
|---|---|---|
| Health | Không INSERT/UPDATE/DELETE | Chỉ gọi host health checks và chuyển status thành JSON (HealthController.cs:15-51). |
| Danh sách/chi tiết/quarantine | SELECT outbox_messages và thống kê | Không ghi DB. |
| Replay/dismiss | UPDATE attempts/next_attempt_at/lease/quarantine/published/dismissed state; INSERT outbox_admin_actions | Repository khóa dòng đích, kiểm tra trạng thái rồi ghi update và action trong một transaction (OutboxRepository.cs:705-850). |
| Demo event | INSERT outbox_messages | Chỉ chạy khi Development/config gate cho phép; audit và insert repository có ranh giới riêng (OutboxController.cs:55-75). |
| Worker publish/retry | UPDATE lease/attempts/published_at/last_error/next_attempt_at/quarantined_at | Broker publish chạy ngoài transaction DB; DB lưu kết quả sau khi gọi broker (OutboxRepository.cs:459-686; OutboxWorker.cs:77-110). |
| Duplicate object | Không có một bảng cố định | IObjectDuplicator chọn aggregate/table, cột copy và transaction theo objectType (ObjectsController.cs:29-46). |

Rollback database không thu hồi được message broker đã publish thành công. Demo event có thể đã insert dù lần ghi audit độc lập thất bại; không khẳng định hai lời gọi này atomic.

## Chưa rõ

Authorization policies and each `ObjectsController` object-type implementation are dispatch-specific; do not assume one generic table or response contract. Outbox schema details and broker runtime status are not live-verified.


