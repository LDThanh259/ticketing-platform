# Inventory — kỹ thuật

> Đây là đặc tả kỹ thuật và kết quả audit tĩnh cho mã nguồn `production/`. Chữ ký có nhãn “đề xuất” chưa tồn tại. Các ví dụ là contract mục tiêu, không phải log runtime đã thu thập.

## Kiến trúc module

Mục tiêu kỹ thuật: Ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời. Dependency chung: MapDefinition, Core, Infrastructure/PostgreSQL; Booking gọi reservation; Catalog phát event provisioning.

~~~mermaid
flowchart LR
  Caller["Actor / module gọi"] --> Entry["API, UI hoặc worker Inventory"]
  Entry --> UseCase["Use case theo từng feature ID"]
  UseCase --> State["Persistence / external adapter"]
  UseCase --> Dependency["Module và hạ tầng phụ thuộc"]
~~~

### Thành phần và luồng dữ liệu

| Thành phần production | Vai trò |
|---|---|
| [InventoryReservationService.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [InventoryProvisioningService.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [EventPublishedConsumer.cs](../../production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [InventoryEndpoints.cs](../../production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [AvailabilityHub.cs](../../production/backend/src/Modules/Ticketing.Inventory/Api/Hubs/AvailabilityHub.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |
| [InventoryNotifyListener.cs](../../production/backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs) | Điểm vào hoặc thành phần chính của các feature được mô tả bên dưới. |

Luồng chuẩn đi từ actor/caller qua endpoint, component hoặc worker; application/service áp quy tắc và scope; persistence/external adapter thực hiện tác dụng phụ; response hoặc event được trả/phát sau ranh giới transaction. Những feature “chưa triển khai” chỉ sử dụng sơ đồ này làm pattern đích.

### Schema dữ liệu dùng chung

| Bảng hiện hữu | Entity | PK | Index/check/FK |
|---|---|---|---|
| [inventory_buckets](../00-tong-quan/schema-du-lieu-production.md#table-inventory_buckets) | InventoryBucket | Id | TicketTypeId UNIQUE; chk_bucket_capacity |
| [inventory_bucket_holds](../00-tong-quan/schema-du-lieu-production.md#table-inventory_bucket_holds) | InventoryBucketHold | Id | BucketId PARTIAL; ExpiresAt PARTIAL; HoldId, BucketId UNIQUE PARTIAL; chk_bucket_hold_quantity |
| [inventory_units](../00-tong-quan/schema-du-lieu-production.md#table-inventory_units) | InventoryUnit | Id | HoldExpiresAt PARTIAL; ShowId, SeatDefinitionId UNIQUE; ShowId, Status |

Chi tiết từng cột, kiểu, bắt buộc/default và nguồn snapshot nằm tại [schema dữ liệu production](../00-tong-quan/schema-du-lieu-production.md). Quan hệ sang module khác thường là UUID mềm và phải được kiểm tra ở application layer.

### Dependency và cấu hình

- Thư viện/service/module: MapDefinition, Core, Infrastructure/PostgreSQL; Booking gọi reservation; Catalog phát event provisioning.
- Biến môi trường/cấu hình: ConnectionStrings__Default, Inventory__HoldTtlMinutes, Inventory__ExpiryWorkerIntervalSeconds, Inventory__ExpiryWorkerBatchSize, RabbitMQ__*.
- Secret phải đến từ secret manager hoặc environment tại runtime, không ghi trong repo/log.


## Quy ước

Envelope, Problem Details, tiền tệ, thời gian, transaction và mã lỗi chung: [Hợp đồng chung](../00-tong-quan/hop-dong-chung.md). Nghiệp vụ: [01-nghiep-vu.md](01-nghiep-vu.md). Triển khai: [03-trien-khai.md](03-trien-khai.md).

<a id="INVENTORY-001"></a>
## INVENTORY-001 — Giữ ghế nguyên tử

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:34) — `public async Task<ReserveSeatsResult> TryHoldSeatsAsync( Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId, DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken ct)` |
| Chữ ký | `public async Task<ReserveSeatsResult> TryHoldSeatsAsync( Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId, DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken ct)` |
| Schema liên quan | [ReserveSeatsResult](#schema-reserveseatsresult) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Distinct và sort inventory unit IDs.
2. Với mỗi ID conditional UPDATE đúng ShowId, Available hoặc Held đã hết hạn.
3. Tăng Version và trả ID/Version từ RETURNING.
4. So affected count với requested count.
5. Caller rollback toàn bộ nếu thiếu ghế.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có raw SQL theo ghế với transaction chung; all-or-nothing phụ thuộc caller; chưa có kết quả benchmark snapshot hiện tại.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ WHERE trực tiếp trên row tránh tái tạo NOT EXISTS bug cũ; bắt buộc tất cả caller rollback khi Success=false; nghiệm thu concurrent và partial availability trên PostgreSQL.

<a id="INVENTORY-002"></a>
## INVENTORY-002 — Giữ capacity GA và allocation

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:107) — `public async Task<ReserveGaResult> TryHoldGaCapacityAsync( Guid showId, Guid bucketId, int quantity, Guid holdId, DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken ct)` |
| Chữ ký | `public async Task<ReserveGaResult> TryHoldGaCapacityAsync( Guid showId, Guid bucketId, int quantity, Guid holdId, DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken ct)` |
| Schema liên quan | [ReserveGaResult](#schema-reservegaresult) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Kiểm tra bucket thuộc show.
2. Conditional UPDATE khi SellableCapacity-SoldQuantity-HeldQuantity>=qty.
3. Trong cùng CTE INSERT allocation HoldId/BucketId/Quantity/Expiry.
4. Trả remaining; nếu không có affected row báo hết chỗ.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Đã có pairing CTE và constraint; booking caller vẫn chưa reject đủ các quantity đầu vào.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ quantity>0 ở boundary và service; kiểm tra overflow tổng; test 300 contenders capacity100 và rollback đồng thời allocation/counter.

<a id="INVENTORY-003"></a>
## INVENTORY-003 — Giải phóng ghế hết hạn

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:312) — `public async Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)` |
| Chữ ký | `public async Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Worker lấy dbNow và batchSize.
2. Claim ghế Held đã hết hạn bằng SKIP LOCKED.
3. Recheck điều kiện hết hạn trên update, xóa ActiveHoldId và tăng Version.
4. RETURNING grouped ShowId để notify.
5. Lặp tới hết backlog với nhường thời gian giữa batch.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- F1/F3 có fix hiện tại và test; chưa có smoke đa replica ở snapshot audit.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Giữ recheck status/expiry trong UPDATE; test seat được rehold trước sweep không bị release; đo backlog với batch500 và interval10s.

<a id="INVENTORY-004"></a>
## INVENTORY-004 — Giải phóng GA hết hạn

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:234) — `public async Task<int> ReleaseExpiredGaBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)` |
| Chữ ký | `public async Task<int> ReleaseExpiredGaBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Claim allocation chưa Released đã hết hạn.
2. Đánh Released trong CTE.
3. Cộng Quantity theo BucketId và giảm HeldQuantity đúng một lần.
4. Trả available mới và notify theo show.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Đã có sweep GA và test multi-replica lịch sử; cần đối chiếu với chốt bán GA chưa hoàn thiện.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Test hai worker không double decrement, sold/expiry race và counter không âm; giao dịch cần khóa cùng thứ tự với MarkSoldAsync.

<a id="INVENTORY-005"></a>
## INVENTORY-005 — Chốt bán inventory

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| CONFLICT | 409 | Xung đột trạng thái | Phiên bản, trạng thái, idempotency hoặc tài nguyên cạnh tranh không cho phép |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:188) — `public async Task MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct)` |
| Chữ ký | `public async Task MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Khóa allocations và units thuộc hold còn hạn.
2. Chuyển seats Held thành Sold có tăng version.
3. Với GA giảm HeldQuantity và tăng SoldQuantity bằng đúng tổng allocation chưa Released.
4. Đánh allocation Released.
5. Kiểm tra affected count; commit cùng Order Paid.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- ~~MarkSoldAsync chỉ đánh bucket_hold Released và không chuyển HeldQuantity sang
  SoldQuantity; confirm GA vẫn trả thành công.~~ **ĐÃ SAI — đã kiểm chứng lại 2026-09-26.**
  Dòng này mô tả một lỗi đã được sửa từ trước và giờ là tài liệu sai. Bằng chứng:
  `InventoryReservationService.MarkSoldAsync` chạy CTE `sold → agg → moved` trong MỘT
  statement, `moved` trừ `HeldQuantity` và cộng `SoldQuantity` theo `SUM(Quantity)` của
  chính các row vừa đánh `Released`, có guard `HeldQuantity >= qty`, và hàm kiểm tra
  `bucketResults.Count != activeBucketQuantities.Count` để fail nếu thiếu bucket nào.
  Test `GaSettlementCounterTests` (6 case, PostgreSQL thật) xác nhận đúng một lần chuyển
  cho GA-only, seat+GA, retry lặp, settlement đồng thời, rollback giữa chừng và hold hết
  hạn. Xem `docs/reports/2026-09-26-BACKEND-booking-buyer-ratelimit-ga.md`.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Bổ sung chuyển counter GA atomic; xác minh mọi unit còn thuộc hold và HoldExpiresAt>dbNow; thiếu unit rollback. Không lấy allocation đã Released để bán lần nữa; test confirm GA, replay và expiry đồng thời.

<a id="INVENTORY-006"></a>
## INVENTORY-006 — Provision ghế khi event publish

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryProvisioningService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs:16) — `public async Task<int> ProvisionSeatsAsync( Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats, CancellationToken ct = default)` |
| Chữ ký | `public async Task<int> ProvisionSeatsAsync( Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats, CancellationToken ct = default)` |
| Schema liên quan | [SeatLayoutItem](#schema-seatlayoutitem) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Đọc layout snapshot và các seat đã provision.
2. Chỉ tạo unit còn thiếu với unique ShowId/SeatDefinitionId.
3. Lưu.
4. Unique conflict xác minh dữ liệu winner; lỗi khác phải retry/fail.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- catch không điều kiện nuốt mọi lỗi rồi đếm hàng hiện có; consumer có thể đánh processed khi mới provision thiếu.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Chỉ bắt unique violation 23505 đúng index dự kiến; cancellation và DB errors propagate; kiểm tra đủ seat và ticketType của winner trước ghi inbox.

<a id="INVENTORY-007"></a>
## INVENTORY-007 — Provision bucket GA

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryProvisioningService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs:70) — `public async Task<Guid?> ProvisionGaBucketAsync( Guid showId, Guid ticketTypeId, int capacity, CancellationToken ct = default)` |
| Chữ ký | `public async Task<Guid?> ProvisionGaBucketAsync( Guid showId, Guid ticketTypeId, int capacity, CancellationToken ct = default)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Tìm bucket theo TicketType.
2. Nếu đã có kiểm tra show và capacity tương thích.
3. Nếu chưa tạo bucket capacity từ contract.
4. Unique conflict đọc winner; lỗi khác thất bại.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Catch toàn bộ và có thể trả null; bucket đã có giữ capacity cũ; chưa có workflow đổi capacity sau publish.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Catch hẹp23505; null sau race phải throw; không tự tăng/giảm capacity của bucket đang bán; tạo work package capacity riêng nếu sản phẩm yêu cầu.

<a id="INVENTORY-008"></a>
## INVENTORY-008 — Tiếp nhận catalog.event.published

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| NOT_FOUND | 404 | Không tìm thấy | ID không tồn tại hoặc được che bởi owner scope |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [EventPublishedConsumer.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs:26) — `public async Task HandleAsync(OutboxMessage message, CancellationToken ct)` |
| Chữ ký | `public async Task HandleAsync(OutboxMessage message, CancellationToken ct)` |
| Schema liên quan | [OutboxMessage](#schema-outboxmessage) |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Dedup bằng consumerName+messageId.
2. Deserialise payload.
3. Với SeatMapSectionId null provision GA bằng TicketType.Capacity.
4. Có section thì lấy layout và provision seats/GA.
5. Chỉ đánh inbox processed sau tất cả hạng vé thành công.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Section không tồn tại bị skip warning nhưng cuối cùng message vẫn processed; không đảm bảo published event có đủ tồn kho.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Missing section/capacity không hợp lệ phải quarantine/retry và báo trạng thái provisioning lỗi; lưu lỗi theo event/ticketType; không công bố sale ready trước kiểm đủ inventory.

<a id="INVENTORY-009"></a>
## INVENTORY-009 — Snapshot tồn kho theo show

### Ví dụ contract tĩnh

Request GET /api/inventory/shows/{showId}/availability: không có request body.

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/inventory/shows/{showId}/availability |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryEndpoints.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:22) — `public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)` |
| Chữ ký | `public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

showId:uuid route.

### Response

200 snapshot chứa seats,buckets,snapshotVersion,serverTime; xem schema wire trong phụ lục Inventory.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Nhận showId.
2. Đọc inventory_units và buckets của show.
3. Tính available GA, snapshotVersion và serverTime.
4. Trả seats/buckets cho client resync.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Endpoint public không kiểm tra visibility Catalog; query seats và buckets tách nhau; snapshotVersion là max seat version không phải phiên bản toàn cục.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Validate show public hoặc quyền organizer; không tiết lộ draft; ghi rõ snapshot chỉ gợi ý và hold là authoritative; định nghĩa cursor/version có xét GA nếu cần phát hiện gap.

<a id="INVENTORY-010"></a>
## INVENTORY-010 — Subscribe và unsubscribe SignalR availability

### Ví dụ contract tĩnh

Request SignalR /hubs/availability; SubscribeShow(Guid), UnsubscribeShow(Guid):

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | SignalR /hubs/availability; SubscribeShow(Guid), UnsubscribeShow(Guid) |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [AvailabilityHub.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Api/Hubs/AvailabilityHub.cs:39) — `public async Task SubscribeShow(Guid showId)` |
| Chữ ký | `public async Task SubscribeShow(Guid showId)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Xác thực kết nối cookie.
2. Validate show bằng IShowAccessibilityChecker.
3. Join group availability:show:{id:N} idempotent.
4. Khi đổi show subscribe mới rồi unsubscribe cũ.
5. Ngắt kết nối dọn membership.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Show checker dựa status show; cần đối chiếu quyền xem event cha; chưa đo giới hạn connections/số show mỗi client.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Api/Hubs/AvailabilityHub.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Kiểm tra public visibility event cha và owner draft; giới hạn số subscription/connection; test anonymous, non-public show, đổi show và reconnect.

<a id="INVENTORY-011"></a>
## INVENTORY-011 — Fanout thay đổi tồn kho qua PostgreSQL

### Ví dụ contract tĩnh

Không có HTTP contract trực tiếp; input/output được mô tả ở phần dưới cho method, event hoặc job.

### Mã lỗi chuẩn hóa

| Code | HTTP | Message | Điều kiện |
|---|---:|---|---|
| INTERNAL_ERROR | 500 | Lỗi nội bộ | Lỗi không dự kiến; log correlationId và không lộ exception |


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | Không có endpoint hiện hữu; xem chữ ký/điểm tích hợp. |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryNotifyListener.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs:43) — `protected override async Task ExecuteAsync(CancellationToken stoppingToken)` |
| Chữ ký | `protected override async Task ExecuteAsync(CancellationToken stoppingToken)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. NOTIFY mang payload chỉ sau commit của transaction phát.
2. Listener mỗi instance nhận và parse.
3. Queue nội bộ tách vòng LISTEN khỏi publisher.
4. Fanout SignalR và SSE legacy.
5. Mất kết nối thì reconnect; client dùng snapshot phục hồi.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- NOTIFY không durable; queue và số kết nối cần được đo; sequence SignalR chỉ theo instance.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs`; cần trace caller/callee trong acceptance.
- Mọi cập nhật liên quan nhiều bảng phải commit atomically hoặc dùng outbox cùng transaction; retry phải idempotent.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Đo backlog và batch size; log malformed payload không dừng worker; đặt giới hạn bộ nhớ và cơ chế resync khi drop; không coi notification là nguồn quyết định giữ vé.

<a id="INVENTORY-012"></a>
## INVENTORY-012 — SSE availability tương thích cũ

### Ví dụ contract tĩnh

Request GET /api/inventory/shows/{showId}/availability-stream: không có request body.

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


| Thuộc tính | Giá trị |
|---|---|
| Trạng thái | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| HTTP/event/job | GET /api/inventory/shows/{showId}/availability-stream |
| Auth | Không phải HTTP trực tiếp; caller chịu trách nhiệm actor/permission. |
| Điểm vào | [InventoryEndpoints.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:22) — `public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)` |
| Chữ ký | `public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)` |
| Schema liên quan | Không có DTO C# nhận diện tự động; xem bảng input/output cụ thể. |

### Request

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

### Response

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

Ví dụ tối thiểu: request phải dùng UUID/UTC/enum đúng schema; response thành công dùng envelope hoặc hình dạng đã nêu; response lỗi dùng `application/problem+json` với `code`, `status`, `traceId`. Không dùng ví dụ này làm dữ liệu seed.

### Xử lý

1. Subscribe broadcaster theo show.
2. Gửi data event theo protocol cũ.
3. Gắn Deprecation và Link sang SignalR.
4. Hủy subscription khi connection ngắt.

### Lỗi và edge case

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Còn public SSE song song authenticated SignalR; cleanup và access policy chưa thống nhất.

### Gọi chéo, transaction, hiệu năng

- Đọc/gọi chính tại `production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs`; cần trace caller/callee trong acceptance.
- Query phải lọc scope trước phân trang, chỉ select trường cần trả và có index cho filter/order chính.
- Không ghi token, secret, chữ ký, dữ liệu thanh toán hoặc payload nhạy cảm vào log. Log cần actor, correlationId và resourceId đã chuẩn hóa.
- Ngân sách mặc định cho API đồng bộ: truy vấn bounded, pageSize tối đa 100, không N+1; worker phải batch, lease/claim và backoff. Giá trị cụ thể cần benchmark staging.

### Việc cần làm cụ thể

Áp cùng visibility policy với snapshot/SignalR; chốt ngày bỏ legacy sau đo sử dụng; trong rollout giữ rollback flag có kiểm thử.

## Phụ lục schema DTO/model

<a id="schema-outboxmessage"></a>
### OutboxMessage

Nguồn: [production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:9](F:/Learn/ticketing-platform/production/backend/src/Ticketing.Infrastructure/Outbox/OutboxRepository.cs:9). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `id` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `aggregateType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `aggregateId` | `string` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `eventType` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `payloadJson` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `occurredAt` | `DateTimeOffset` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `publishedAt` | `DateTimeOffset?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `attempts` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `nextAttemptAt` | `DateTimeOffset` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `lastError` | `string?` | nullable | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-reservegaresult"></a>
### ReserveGaResult

Nguồn: [production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationResults.cs:19](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationResults.cs:19). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `success` | `bool` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `available` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-reserveseatsresult"></a>
### ReserveSeatsResult

Nguồn: [production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationResults.cs:9](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationResults.cs:9). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `success` | `bool` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `requestedCount` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `reservedCount` | `int` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `versions` | `IReadOnlyDictionary<Guid, long>?` | nullable; default `null` | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |

<a id="schema-seatlayoutitem"></a>
### SeatLayoutItem

Nguồn: [production/backend/src/Modules/Ticketing.MapDefinition/Application/Abstractions/IMapDefinitionReader.cs:26](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.MapDefinition/Application/Abstractions/IMapDefinitionReader.cs:26). Cột yêu cầu phản ánh khai báo C#, chưa chứng minh mọi boundary đã validate runtime. Quy tắc ghi “đích/đề xuất” là yêu cầu bổ sung.

| Trường wire | Kiểu | Khai báo/default | Quy tắc |
|---|---|---|---|
| `seatDefinitionId` | `Guid` | required | UUID hợp lệ; tồn tại và thuộc scope của actor; GUID hợp lệ chưa chứng minh được quyền. |
| `rowLabel` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
| `seatNumber` | `string` | required | Theo kiểu/nullability/default; validate nghiệp vụ tại mục chức năng. Chưa suy max length khi nguồn không khai báo. |
