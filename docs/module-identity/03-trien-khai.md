# Identity — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: Keycloak__Authority, Keycloak__ClientId, Keycloak__ClientSecret, Keycloak__RedirectUri, Keycloak__PostLogoutRedirectUri, ConnectionStrings__Default, Redis__ConnectionString.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: IdentityDbContext.
- Project/artefact: [Ticketing.Identity.csproj](../../production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;Port=5432;Database=<db>;Username=<user>;Password=<secret>` |
| `Keycloak__Authority` | `https://<id-host>/realms/<realm>` |
| `Keycloak__ClientId` | `<client-id>` |
| `Keycloak__ClientSecret` | `<secret>` |
| `Redis__ConnectionString` | `<redis-host>:6379` |

Lệnh migration staging/production phải chạy qua job riêng, sau khi review SQL: `dotnet ef database update --project production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context IdentityDbContext`. Không chạy đồng thời trên nhiều API instance.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Sinh SQL idempotent/review từ context `IdentityDbContext` với module project [Ticketing.Identity.csproj](../../production/backend/src/Modules/Ticketing.Identity/Ticketing.Identity.csproj) và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; backup rồi áp dụng staging trước production.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: đăng nhập PKCE, callback, /auth/session, quyền admin và tenant scope. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="IDENTITY-001"></a>[IDENTITY-001](02-ky-thuat.md#IDENTITY-001) | GET /api/v1/session: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-002"></a>[IDENTITY-002](02-ky-thuat.md#IDENTITY-002) | POST /api/v1/session/refresh: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-003"></a>[IDENTITY-003](02-ky-thuat.md#IDENTITY-003) | GET /api/org/{orgId}/resource: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-004"></a>[IDENTITY-004](02-ky-thuat.md#IDENTITY-004) | GET /api/org/{orgId}/resource-hidden: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-005"></a>[IDENTITY-005](02-ky-thuat.md#IDENTITY-005) | GET /auth/login: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-006"></a>[IDENTITY-006](02-ky-thuat.md#IDENTITY-006) | GET /auth/callback: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-007"></a>[IDENTITY-007](02-ky-thuat.md#IDENTITY-007) | POST /auth/logout: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-008"></a>[IDENTITY-008](02-ky-thuat.md#IDENTITY-008) | GET /api/v1/identity/audit: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-009"></a>[IDENTITY-009](02-ky-thuat.md#IDENTITY-009) | GET /api/v1/identity/users: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-010"></a>[IDENTITY-010](02-ky-thuat.md#IDENTITY-010) | GET /api/v1/identity/users/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-011"></a>[IDENTITY-011](02-ky-thuat.md#IDENTITY-011) | PATCH /api/v1/identity/users/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-012"></a>[IDENTITY-012](02-ky-thuat.md#IDENTITY-012) | POST /api/v1/identity/users/{id:guid}/lock: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-013"></a>[IDENTITY-013](02-ky-thuat.md#IDENTITY-013) | POST /api/v1/identity/users/{id:guid}/unlock: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-014"></a>[IDENTITY-014](02-ky-thuat.md#IDENTITY-014) | POST /api/v1/identity/users/{id:guid}/ban: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-015"></a>[IDENTITY-015](02-ky-thuat.md#IDENTITY-015) | POST /api/v1/identity/users/{id:guid}/unban: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-016"></a>[IDENTITY-016](02-ky-thuat.md#IDENTITY-016) | POST /api/v1/identity/users/{id:guid}/disable: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-017"></a>[IDENTITY-017](02-ky-thuat.md#IDENTITY-017) | POST /api/v1/identity/users/{id:guid}/enable: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-018"></a>[IDENTITY-018](02-ky-thuat.md#IDENTITY-018) | POST /api/v1/identity/users/{id:guid}/revoke-sessions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-019"></a>[IDENTITY-019](02-ky-thuat.md#IDENTITY-019) | GET /api/v1/identity/roles: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-020"></a>[IDENTITY-020](02-ky-thuat.md#IDENTITY-020) | POST /api/v1/identity/roles: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-021"></a>[IDENTITY-021](02-ky-thuat.md#IDENTITY-021) | PUT /api/v1/identity/roles/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-022"></a>[IDENTITY-022](02-ky-thuat.md#IDENTITY-022) | DELETE /api/v1/identity/roles/{id:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-023"></a>[IDENTITY-023](02-ky-thuat.md#IDENTITY-023) | GET /api/v1/identity/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-024"></a>[IDENTITY-024](02-ky-thuat.md#IDENTITY-024) | POST /api/v1/identity/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-025"></a>[IDENTITY-025](02-ky-thuat.md#IDENTITY-025) | GET /api/v1/identity/roles/{roleId:guid}/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-026"></a>[IDENTITY-026](02-ky-thuat.md#IDENTITY-026) | POST /api/v1/identity/roles/{roleId:guid}/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-027"></a>[IDENTITY-027](02-ky-thuat.md#IDENTITY-027) | DELETE /api/v1/identity/roles/{roleId:guid}/permissions/{permissionId:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-028"></a>[IDENTITY-028](02-ky-thuat.md#IDENTITY-028) | GET /api/v1/identity/users/{userId:guid}/roles: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-029"></a>[IDENTITY-029](02-ky-thuat.md#IDENTITY-029) | POST /api/v1/identity/users/{userId:guid}/roles: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-030"></a>[IDENTITY-030](02-ky-thuat.md#IDENTITY-030) | DELETE /api/v1/identity/users/{userId:guid}/roles/{roleId:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-031"></a>[IDENTITY-031](02-ky-thuat.md#IDENTITY-031) | GET /api/v1/identity/users/{userId:guid}/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-032"></a>[IDENTITY-032](02-ky-thuat.md#IDENTITY-032) | POST /api/v1/identity/users/{userId:guid}/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-033"></a>[IDENTITY-033](02-ky-thuat.md#IDENTITY-033) | DELETE /api/v1/identity/users/{userId:guid}/permissions/{permissionId:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-034"></a>[IDENTITY-034](02-ky-thuat.md#IDENTITY-034) | GET /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-035"></a>[IDENTITY-035](02-ky-thuat.md#IDENTITY-035) | POST /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-036"></a>[IDENTITY-036](02-ky-thuat.md#IDENTITY-036) | DELETE /api/v1/orgs/{orgId:guid}/members/{userId:guid}/roles/{roleId:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-037"></a>[IDENTITY-037](02-ky-thuat.md#IDENTITY-037) | GET /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-038"></a>[IDENTITY-038](02-ky-thuat.md#IDENTITY-038) | POST /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-039"></a>[IDENTITY-039](02-ky-thuat.md#IDENTITY-039) | DELETE /api/v1/orgs/{orgId:guid}/members/{userId:guid}/permissions/{permissionId:guid}: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-040"></a>[IDENTITY-040](02-ky-thuat.md#IDENTITY-040) | POST /api/v1/orgs; POST /api/v1/orgs/{id}/review: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | Giữ feature flag/route tắt; không tạo dữ liệu mới |
| <a id="IDENTITY-041"></a>[IDENTITY-041](02-ky-thuat.md#IDENTITY-041) | Kiểm tra quyền effective và cache invalidation: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit |
| <a id="IDENTITY-042"></a>[IDENTITY-042](02-ky-thuat.md#IDENTITY-042) | Authorization policy trên admin/review/refund: happy path, auth, validation, retry/concurrency | Code policy + local security regression pass; PostgreSQL/staging smoke còn cần chạy | Giữ feature flag/route tắt; không tạo dữ liệu mới |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện rollback ứng dụng trước; chỉ hạ migration Identity khi migration có Down an toàn và không mất phiên/audit.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
