# Inventory — triển khai và nghiệm thu

> Phạm vi là artefact production. Các lệnh dưới đây là runbook cần chạy trong CI/staging; audit này không thực thi build, migration, seed hay deploy.

## Điều kiện và cấu hình

- Runtime: .NET 10 cho backend; Node 24/nginx cho frontend; PostgreSQL 16 và RabbitMQ 3.13 theo compose production.
- Cấu hình liên quan: ConnectionStrings__Default, Inventory__HoldTtlMinutes, Inventory__ExpiryWorkerIntervalSeconds, Inventory__ExpiryWorkerBatchSize, RabbitMQ__*.
- Secret chỉ cấp qua secret manager/environment ở thời điểm chạy; không commit và không in ra log.
- Database/context: InventoryDbContext.
- Project/artefact: [Ticketing.Inventory.csproj](../../production/backend/src/Modules/Ticketing.Inventory/Ticketing.Inventory.csproj).

## Môi trường mẫu

- Local: Windows/macOS/Linux có Docker; hoặc .NET SDK 9 và Node.js 24 cài trực tiếp. Dependency dùng PostgreSQL 16, RabbitMQ 3.13 và Keycloak theo cấu hình dự án.
- Staging/production: Linux container, filesystem/bucket bền vững cho media, TLS tại ingress, đồng bộ UTC/NTP, secret manager, backup và telemetry tập trung.
- Không dùng credential mặc định của compose cho staging/production.

| Biến | Giá trị mẫu không chứa secret thật |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__Default` | `Host=<db-host>;...` |
| `Inventory__HoldTtlMinutes` | `15` |
| `Inventory__ExpiryWorkerIntervalSeconds` | `10` |
| `Inventory__ExpiryWorkerBatchSize` | `500` |
| `RabbitMQ__HostName` | `<rabbit-host>` |

Lệnh migration staging/production phải chạy qua job riêng, sau khi review SQL: `dotnet ef database update --project production/backend/src/Modules/Ticketing.Inventory/Ticketing.Inventory.csproj --startup-project production/backend/src/Ticketing.Api/Ticketing.Api.csproj --context InventoryDbContext`. Không chạy đồng thời trên nhiều API instance.

## Local, staging và production

1. Local: tạo file environment riêng đã bị ignore, khởi động dependency bằng compose, migrate database phát triển, chạy API/frontend và smoke các ID của module.
2. Staging: build image đúng commit, restore bản sao dữ liệu đã che, chạy migration job, deploy API/worker/frontend và lưu bằng chứng acceptance.
3. Production: backup/restore-check, deploy canary bằng image digest đã qua staging, chạy smoke chỉ với dữ liệu kiểm soát rồi tăng traffic theo chỉ số.

## CI/CD

Pipeline phải build artefact production, chạy test phù hợp, kiểm tra migration SQL và secret/dependency scan, đẩy image theo digest, deploy staging, chạy smoke theo ID, giữ approval production và có bước rollback image. Đường dẫn CI hiện phải được rà lại theo project thật trong `production/backend/src/Ticketing.Api`; không dùng entry point legacy.


## Build, migration và khởi động

1. Restore/build từ project thật `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; không dùng đường dẫn solution gốc đang trỏ project cũ.
2. Sinh SQL idempotent/review từ context `InventoryDbContext` với module project [Ticketing.Inventory.csproj](../../production/backend/src/Modules/Ticketing.Inventory/Ticketing.Inventory.csproj) và startup project `production/backend/src/Ticketing.Api/Ticketing.Api.csproj`; backup rồi áp dụng staging trước production.
3. Build image bằng [Dockerfile](../../production/backend/Dockerfile), gắn digest và SBOM; khởi động sau PostgreSQL/RabbitMQ/Keycloak theo dependency.
4. Chờ `/health/live` và `/health/ready`, sau đó chạy smoke qua nginx/reverse proxy thực.

## Smoke và quan sát

Smoke bắt buộc: provision, snapshot, hold ghế/GA, expiry, SignalR và reconnect. Mỗi lần chạy phải lưu thời gian, commit/image digest, environment, request đã che dữ liệu nhạy cảm, status/response, correlation ID và kết quả DB/event có thể đối chiếu. Theo dõi error rate, latency, DB locks, worker lag, queue depth và log authorization trong thời gian canary.

Evidence hiện tại: [2026-09-11-INVENTORY-001-012.md](../reports/2026-09-11-INVENTORY-001-012.md) ghi PostgreSQL acceptance trên canonical Compose `production/docker-compose.yml` port `5433` đạt `94/94`, gồm cả HTTP/internal confirm boundary. Đây là bằng chứng local cho Phase 6; staging smoke và rollback drill vẫn chưa hoàn tất nên chưa đóng go-live.

Boundary note: internal confirm truyền expected seat/GA inventory vào `MarkSoldAsync`; regression HTTP cho expired hold, thiếu seat inventory và confirm song song đều đi qua `/internal/holds/{holdId}/confirm`. Service boundary tiếp tục cover counter mismatch và các nhánh GA rollback.

## Ma trận nghiệm thu theo chức năng

| ID | Smoke tối thiểu | Gate trước go-live | Rollback chức năng |
|---|---|---|---|
| <a id="INVENTORY-001"></a>[INVENTORY-001](02-ky-thuat.md#INVENTORY-001) | Giữ ghế nguyên tử: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-002"></a>[INVENTORY-002](02-ky-thuat.md#INVENTORY-002) | Giữ capacity GA và allocation: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-003"></a>[INVENTORY-003](02-ky-thuat.md#INVENTORY-003) | Giải phóng ghế hết hạn: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-004"></a>[INVENTORY-004](02-ky-thuat.md#INVENTORY-004) | Giải phóng GA hết hạn: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-005"></a>[INVENTORY-005](02-ky-thuat.md#INVENTORY-005) | Chốt bán inventory: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-006"></a>[INVENTORY-006](02-ky-thuat.md#INVENTORY-006) | Provision ghế khi event publish: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-007"></a>[INVENTORY-007](02-ky-thuat.md#INVENTORY-007) | Provision bucket GA: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-008"></a>[INVENTORY-008](02-ky-thuat.md#INVENTORY-008) | Tiếp nhận catalog.event.published: happy path, auth, validation, retry/concurrency | Đóng thiếu sót P0; test integration PostgreSQL và security pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-009"></a>[INVENTORY-009](02-ky-thuat.md#INVENTORY-009) | GET /api/inventory/shows/{showId}/availability: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-010"></a>[INVENTORY-010](02-ky-thuat.md#INVENTORY-010) | SignalR /hubs/availability; SubscribeShow(Guid), UnsubscribeShow(Guid): happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-011"></a>[INVENTORY-011](02-ky-thuat.md#INVENTORY-011) | Fanout thay đổi tồn kho qua PostgreSQL: happy path, auth, validation, retry/concurrency | Acceptance và regression luồng phụ thuộc pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |
| <a id="INVENTORY-012"></a>[INVENTORY-012](02-ky-thuat.md#INVENTORY-012) | GET /api/inventory/shows/{showId}/availability-stream: happy path, auth, validation, retry/concurrency | Smoke và contract check pass | dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking |

## Rollback và go-live

1. Trước deploy: xác nhận backup/restore, migration forward/down, tương thích N-1, quota và dashboard/alert.
2. Canary một instance/nhóm actor; kiểm tra smoke và chỉ số trên.
3. Nếu vượt ngưỡng lỗi hoặc sai dữ liệu: ngừng traffic/worker tạo mới, thực hiện dừng worker trước; đối chiếu Held/Sold và allocations, không sửa counter thủ công khi chưa khóa booking.
4. Sau rollback: giữ ledger/outbox/inbox/audit, đối soát tác dụng phụ ngoài hệ thống và viết incident record.
5. Chỉ đánh dấu chức năng “đầy đủ” khi bằng chứng runtime được liên kết vào đúng ID trong tài liệu.
