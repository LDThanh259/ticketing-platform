# Inventory — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Booking, worker và khách xem tồn kho

**Mục tiêu:** Ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Phụ thuộc:** MapDefinition, Core, Infrastructure/PostgreSQL; Booking gọi reservation; Catalog phát event provisioning.

**Rủi ro chi phối:** Provisioning nuốt lỗi rộng; GA chốt bán chưa chuyển counter; snapshot không phải bằng chứng mua vé.

**Kết luận production-ready:** Chưa. Nhóm này còn 3 chức năng P0 và 0 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [INVENTORY-001](#INVENTORY-001) | Giữ ghế nguyên tử | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-002](#INVENTORY-002) | Giữ capacity GA và allocation | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-003](#INVENTORY-003) | Giải phóng ghế hết hạn | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-004](#INVENTORY-004) | Giải phóng GA hết hạn | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-005](#INVENTORY-005) | Chốt bán inventory | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-006](#INVENTORY-006) | Provision ghế khi event publish | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-007](#INVENTORY-007) | Provision bucket GA | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-008](#INVENTORY-008) | Tiếp nhận catalog.event.published | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-009](#INVENTORY-009) | Snapshot tồn kho theo show | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-010](#INVENTORY-010) | Subscribe và unsubscribe SignalR availability | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-011](#INVENTORY-011) | Fanout thay đổi tồn kho qua PostgreSQL | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [INVENTORY-012](#INVENTORY-012) | SSE availability tương thích cũ | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="INVENTORY-001"></a>
## INVENTORY-001 — Giữ ghế nguyên tử

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần giữ ghế nguyên tử để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Distinct và sort inventory unit IDs.
2. Với mỗi ID conditional UPDATE đúng ShowId, Available hoặc Held đã hết hạn.
3. Tăng Version và trả ID/Version từ RETURNING.
4. So affected count với requested count.
5. Caller rollback toàn bộ nếu thiếu ghế.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có raw SQL theo ghế với transaction chung; all-or-nothing phụ thuộc caller; chưa có kết quả benchmark snapshot hiện tại.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:34) — `public async Task<ReserveSeatsResult> TryHoldSeatsAsync( Guid showId, IReadOnlyCollection<Guid> inventoryUnitIds, Guid holdId, DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-002"></a>
## INVENTORY-002 — Giữ capacity GA và allocation

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần giữ capacity ga và allocation để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra bucket thuộc show.
2. Conditional UPDATE khi SellableCapacity-SoldQuantity-HeldQuantity>=qty.
3. Trong cùng CTE INSERT allocation HoldId/BucketId/Quantity/Expiry.
4. Trả remaining; nếu không có affected row báo hết chỗ.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Đã có pairing CTE và constraint; booking caller vẫn chưa reject đủ các quantity đầu vào.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:107) — `public async Task<ReserveGaResult> TryHoldGaCapacityAsync( Guid showId, Guid bucketId, int quantity, Guid holdId, DateTime expiresAt, DateTime dbNow, NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-003"></a>
## INVENTORY-003 — Giải phóng ghế hết hạn

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần giải phóng ghế hết hạn để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Worker lấy dbNow và batchSize.
2. Claim ghế Held đã hết hạn bằng SKIP LOCKED.
3. Recheck điều kiện hết hạn trên update, xóa ActiveHoldId và tăng Version.
4. RETURNING grouped ShowId để notify.
5. Lặp tới hết backlog với nhường thời gian giữa batch.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- F1/F3 có fix hiện tại và test; chưa có smoke đa replica ở snapshot audit.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:312) — `public async Task<int> ReleaseExpiredBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-004"></a>
## INVENTORY-004 — Giải phóng GA hết hạn

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần giải phóng ga hết hạn để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Claim allocation chưa Released đã hết hạn.
2. Đánh Released trong CTE.
3. Cộng Quantity theo BucketId và giảm HeldQuantity đúng một lần.
4. Trả available mới và notify theo show.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Đã có sweep GA và test multi-replica lịch sử; cần đối chiếu với chốt bán GA chưa hoàn thiện.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:234) — `public async Task<int> ReleaseExpiredGaBatchAsync(int batchSize, DateTime dbNow, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-005"></a>
## INVENTORY-005 — Chốt bán inventory

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần chốt bán inventory để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Khóa allocations và units thuộc hold còn hạn.
2. Chuyển seats Held thành Sold có tăng version.
3. Với GA giảm HeldQuantity và tăng SoldQuantity bằng đúng tổng allocation chưa Released.
4. Đánh allocation Released.
5. Kiểm tra affected count; commit cùng Order Paid.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- MarkSoldAsync chỉ đánh bucket_hold Released và không chuyển HeldQuantity sang SoldQuantity; confirm GA vẫn trả thành công.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryReservationService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs:188) — `public async Task MarkSoldAsync(Guid holdId, DateTime dbNow, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-006"></a>
## INVENTORY-006 — Provision ghế khi event publish

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần provision ghế khi event publish để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc layout snapshot và các seat đã provision.
2. Chỉ tạo unit còn thiếu với unique ShowId/SeatDefinitionId.
3. Lưu.
4. Unique conflict xác minh dữ liệu winner; lỗi khác phải retry/fail.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- catch không điều kiện nuốt mọi lỗi rồi đếm hàng hiện có; consumer có thể đánh processed khi mới provision thiếu.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryProvisioningService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs:16) — `public async Task<int> ProvisionSeatsAsync( Guid showId, Guid ticketTypeId, IReadOnlyList<SeatLayoutItem> seats, CancellationToken ct = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-007"></a>
## INVENTORY-007 — Provision bucket GA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần provision bucket ga để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tìm bucket theo TicketType.
2. Nếu đã có kiểm tra show và capacity tương thích.
3. Nếu chưa tạo bucket capacity từ contract.
4. Unique conflict đọc winner; lỗi khác thất bại.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Catch toàn bộ và có thể trả null; bucket đã có giữ capacity cũ; chưa có workflow đổi capacity sau publish.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryProvisioningService.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/InventoryProvisioningService.cs:70) — `public async Task<Guid?> ProvisionGaBucketAsync( Guid showId, Guid ticketTypeId, int capacity, CancellationToken ct = default)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-008"></a>
## INVENTORY-008 — Tiếp nhận catalog.event.published

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần tiếp nhận catalog.event.published để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Dedup bằng consumerName+messageId.
2. Deserialise payload.
3. Với SeatMapSectionId null provision GA bằng TicketType.Capacity.
4. Có section thì lấy layout và provision seats/GA.
5. Chỉ đánh inbox processed sau tất cả hạng vé thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Section không tồn tại bị skip warning nhưng cuối cùng message vẫn processed; không đảm bảo published event có đủ tồn kho.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventPublishedConsumer.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Application/EventPublishedConsumer.cs:26) — `public async Task HandleAsync(OutboxMessage message, CancellationToken ct)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-009"></a>
## INVENTORY-009 — Snapshot tồn kho theo show

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần snapshot tồn kho theo show để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhận showId.
2. Đọc inventory_units và buckets của show.
3. Tính available GA, snapshotVersion và serverTime.
4. Trả seats/buckets cho client resync.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Endpoint public không kiểm tra visibility Catalog; query seats và buckets tách nhau; snapshotVersion là max seat version không phải phiên bản toàn cục.

**Dữ liệu vào**

showId:uuid route.

**Dữ liệu ra**

200 snapshot chứa seats,buckets,snapshotVersion,serverTime; xem schema wire trong phụ lục Inventory.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryEndpoints.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:22) — `public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-010"></a>
## INVENTORY-010 — Subscribe và unsubscribe SignalR availability

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần subscribe và unsubscribe signalr availability để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực kết nối cookie.
2. Validate show bằng IShowAccessibilityChecker.
3. Join group availability:show:{id:N} idempotent.
4. Khi đổi show subscribe mới rồi unsubscribe cũ.
5. Ngắt kết nối dọn membership.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Show checker dựa status show; cần đối chiếu quyền xem event cha; chưa đo giới hạn connections/số show mỗi client.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AvailabilityHub.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Api/Hubs/AvailabilityHub.cs:39) — `public async Task SubscribeShow(Guid showId)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-011"></a>
## INVENTORY-011 — Fanout thay đổi tồn kho qua PostgreSQL

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần fanout thay đổi tồn kho qua postgresql để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. NOTIFY mang payload chỉ sau commit của transaction phát.
2. Listener mỗi instance nhận và parse.
3. Queue nội bộ tách vòng LISTEN khỏi publisher.
4. Fanout SignalR và SSE legacy.
5. Mất kết nối thì reconnect; client dùng snapshot phục hồi.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- NOTIFY không durable; queue và số kết nối cần được đo; sequence SignalR chỉ theo instance.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryNotifyListener.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs:43) — `protected override async Task ExecuteAsync(CancellationToken stoppingToken)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="INVENTORY-012"></a>
## INVENTORY-012 — SSE availability tương thích cũ

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò booking, worker và khách xem tồn kho, tôi cần sse availability tương thích cũ để ngăn bán trùng ghế và bán vượt sức chứa GA; cung cấp tồn kho tức thời.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Subscribe broadcaster theo show.
2. Gửi data event theo protocol cũ.
3. Gắn Deprecation và Link sang SignalR.
4. Hủy subscription khi connection ngắt.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Còn public SSE song song authenticated SignalR; cleanup và access policy chưa thống nhất.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [InventoryEndpoints.cs](F:/Learn/ticketing-platform/production/backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs:22) — `public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)`.

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
