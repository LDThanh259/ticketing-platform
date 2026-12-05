# Báo cáo triển khai map riêng của show

Ngày: 2026-11-29. Nhánh: `feat/checkout-wallet-v2`.

Đây là báo cáo lịch sử của lần triển khai ngày 2026-11-29. Số liệu test, trạng thái Git và thay đổi frontend bên dưới thuộc nhánh/lần chạy đó, không phải kết quả kiểm chứng của nhánh backend/VPS ngày 2026-12-05.

## Cập nhật phạm vi backend/VPS ngày 2026-12-05

Nhánh `feat/backend-vps-deploy` giữ toàn bộ backend và cấu hình VPS, đồng thời giữ frontend, thiết kế, CI và Compose cơ sở theo `origin/main`. Để frontend này tiếp tục hoạt động, backend cung cấp snapshot bất biến thật qua `mapVersionId` trong editor/lưu cấu hình và giữ endpoint gán map-version trả 200. Endpoint đó chép snapshot đã chọn vào map riêng của show sau các kiểm tra quyền, trạng thái và inventory/order. `show_maps` vẫn là nguồn dữ liệu; không fallback sang mẫu venue. Chi tiết hiện hành nằm trong [ADR map riêng của show](../adr/2026-11-29-show-owned-maps.md).

Phần mô tả endpoint 410 và client frontend mới bên dưới được giữ để giải thích lần triển khai cũ; đã được thay thế bởi phương án tương thích nêu trên trong nhánh backend/VPS. Contract API show map nằm trong `docs/api/openapi-show-maps.yaml`; OpenAPI hiện dùng để sinh client và mã client frontend giữ nguyên theo `main`.

Migration dữ liệu mới `20261205140000_ProjectShowMapLegacySnapshots` sửa các pointer tương thích bị thiếu hoặc lệch trong database từng chạy refactor cũ. Nguồn sao chép là JSON của map show hiện có; không ghi đè snapshot lịch sử, không sửa map show và không fallback sang mẫu venue. Migration này bổ sung cho năm migration lịch sử được báo cáo bên dưới.

## Phạm vi và trạng thái

Đã tiếp tục phần thay đổi đang dở trong working tree theo kế hoạch tách map mẫu venue và map riêng của show. Phạm vi lần này là hoàn thiện code, migration mở rộng/backfill, kiểm tra integrity, API/frontend và test. Đã áp dụng migration và cutover database ứng dụng `ticketing_dev` ngày 2026-11-29; chưa xóa schema legacy (pha F). Xem [báo cáo áp dụng migration](show-map-migration-2026-11-29.md).

Giữ nguyên index Git gồm 78 file đã staged từ trước. Các thay đổi bổ sung nằm ở working tree; không stage, commit, reset hoặc pull thêm. Các tài liệu Word/PDF và báo cáo admin UI đã có không thuộc phạm vi chỉnh sửa này.

## Các phần đã hoàn thiện

### Catalog và map show

- Show sở hữu một JSON snapshot và projection `show_map_images`, `show_map_sections`, `show_map_seats`; đọc theo ShowId, không fallback sang map venue hoặc `map_versions`.
- Sao chép đầy đủ ảnh, rotation, hình học, sections, rows, seats và trạng thái active. Đổi mẫu venue về sau không đổi show đã sao chép.
- Khởi tạo revision 1; kiểm tra ExpectedRevision và serialize theo thứ tự khóa venue → event, thống nhất với workflow gửi duyệt. Map và cấu hình vé cùng bảo vệ bằng ConfigRevision.
- Trong mô hình hiện có, quyền sửa tương ứng **Event.Draft + Show.Scheduled**. PendingReview khóa map, assignment, capacity và draft JSON; reject về Draft cho phép sửa lại.
- Chọn lại mẫu gỡ toàn bộ allocation/liên kết khu trong cùng transaction. Sửa map thông thường giữ assignment còn hợp lệ và gỡ assignment bị ảnh hưởng. Từ chối sửa khi show đã phát sinh inventory/order.
- Xử lý đúng EF identity khi chuyển ghế sang section khác và hoán đổi nhãn/số ghế, tránh xung đột khóa tạm thời trong transaction.
- Đổi venue/mode gỡ map cũ bằng cùng service. Nhân bản event tạo map cho ShowId mới trước lần lưu aggregate.
- Reader và validation trước gửi duyệt đối chiếu JSON với projection quan hệ; seated capacity phải khớp tập seat active được cấp.

### Inventory, Booking và Ticketing

- Provision inventory chỉ từ map show. Giữ tên cột `SeatDefinitionId` để tránh migration đổi tên; ý nghĩa là SeatId trong map show, không resolve sang MapDefinition.
- Checkout kiểm tra show, ticket type, inventory unit và seat active thuộc đúng section trước khi chụp snapshot.
- Allocation lưu ShowId, InventoryUnitId, ordinal, nhãn ghế và section. Partial unique index chặn allocation active trùng `(ShowId, InventoryUnitId)`.
- Expiry/cancel cập nhật ReleasedAt trong transaction của trạng thái order/hold. Checkout cũng nhả allocation đã hết hạn dưới khóa order, không đợi sweeper.
- Issuer copy snapshot allocation, kiểm tra ShowId/ordinal, retry idempotent theo `(OrderItemId, Ordinal)`. GA không cần allocation. Writer mới không ghi MapVersionId.
- Refund hiện không restock inventory Sold, nên revoke không tự nhả allocation. Chỉ thêm quyền bán lại sau refund khi inventory, trạng thái order và ReleasedAt được thay đổi nguyên tử theo nghiệp vụ.

### API và frontend

- API map show: `GET /api/catalog/shows/{id}/map/edit`, `PUT /api/catalog/shows/{id}/map`, `POST /api/catalog/shows/{id}/map/from-template`.
- Sửa client gọi nhầm prefix `/api/map/shows/...`. Payload lưu đầy đủ snapshot và revision show; cache/recovery theo show.
- Endpoint gán map-version cũ trả 410; alias legacy-map chỉ trả map show đã copy. Không tái tạo map lịch sử từ venue trong startup.
- Editor dùng map show, có xác nhận khi dùng lại mẫu, readonly ngoài Nháp. Wizard và public viewer dùng map đã sao chép; show đã có map không bị phụ thuộc vào template hiện tại.
- Cập nhật OpenAPI, DTO và client TypeScript được sinh từ OpenAPI.

### Migration và đối soát

- `AddShowMaps` backfill đúng snapshot của MapVersionId đang gán; dừng rõ nếu thiếu/không hỗ trợ snapshot, không tự dựng lịch sử từ venue hiện tại.
- `SourceVenueMapRevision` để NULL khi không chứng minh được nguồn; không suy từ VersionNumber.
- `HardenShowMapIntegrity` bổ sung FK ghép show/section/seat và preflight assignment sai hoặc inactive. `Down` giữ index do migration trước sở hữu; test hạ/nâng lại migration xác nhận FK và dữ liệu backfill còn nguyên.
- `AddShowSeatAllocationSnapshots` backfill ShowId, kiểm tra inventory/ticket snapshot, chỉ đánh dấu release khi dữ liệu nghiệp vụ chứng minh, và từ chối duplicate active.
- Giữ bảng/cột legacy để đối chiếu. Down của Booking dừng khi writer mới đã ghi allocation không còn MapVersionId, tránh rollback giả bằng ID chế.
- Thêm `scripts/audit_show_map_split.sql`: transaction REPEATABLE READ READ ONLY, thống kê số dòng, missing maps, projection, assignment, active duplicates, allocation/inventory/show và ticket snapshots.

## Quyết định tương thích

Xem `docs/adr/2026-11-29-show-owned-maps.md`. Giá trị SalesMode hiện có `GeneralAdmission = 1` mang nghĩa Unmapped; `Mapped = 2`; `Unconfigured = 0` chỉ cho nháp. Loại section vẫn Ga/Seated độc lập. Các cột/DTO/utility legacy được giữ cho giai đoạn expand; handler gán version cũ không đăng ký hoặc expose để ghi show mới.

## Kiểm chứng

Backend chạy bằng `scripts/test.ps1`, mỗi suite một process. Sau lượt chạy toàn bộ, chạy lại ba suite chịu ảnh hưởng để kiểm tra các sửa lỗi cuối cùng. Các suite không bị thay đổi dùng kết quả thành công từ lượt chạy toàn bộ.

| Suite | Passed | Skipped | Lượt xác nhận |
| --- | ---: | ---: | --- |
| Catalog | 284 | 0 | Chạy lại toàn suite |
| API | 775 | 10 | Chạy lại toàn suite |
| Inventory/Booking | 230 | 0 | 222 pass toàn suite + 8 pass khi retry lỗi kết nối DB |
| Admission | 86 | 0 | Lượt toàn bộ |
| MapDefinition | 78 | 0 | Lượt toàn bộ |
| Media | 140 | 0 | Lượt toàn bộ |
| Notification | 73 | 1 | Lượt toàn bộ |
| OrganizerCenter | 51 | 0 | Lượt toàn bộ |

Các test bỏ qua yêu cầu RabbitMQ/Redis kiểm thử riêng chưa được cấu hình. Không coi chúng là đã pass.

Lượt Inventory/Booking toàn suite có 8 lỗi khởi tạo fixture do PostgreSQL `53300: too many clients already`, không phải assertion nghiệp vụ. Sau khi process kết thúc và giải phóng kết nối, chạy lại đúng 8 test lỗi trong process mới: **8/8 pass**. Giữ cả log thất bại và log retry để không trình bày sai rằng lượt toàn suite đó đã xanh ngay từ đầu. Tổng kết quả backend gộp theo test duy nhất: **1.717 pass, 11 skip**; không đếm lặp nhóm PostgreSQL và nhóm retry.

Sau khi sửa `Down` của migration hardening, chạy lại nhóm `ShowMapPostgresTests`: **6/6 pass**, gồm kiểm tra backfill có dữ liệu, giữ nguyên snapshot, hạ/nâng lại migration và FK cũ. Các test Catalog mới khác bao phủ isolation giữa hai show, ảnh/template độc lập, revision/state guard, thay mẫu, validation projection và duplicate event.

Frontend: **64 file test, 639/639 test pass**. Typecheck, ESLint và build production thành công. Build còn cảnh báo chunk lớn và annotation từ thư viện SignalR; không có lỗi build.

EF `migrations has-pending-model-changes`: Catalog, Booking và Ticketing đều báo không có model change chưa tạo migration. `git diff --check` thành công (dùng cấu hình theo lệnh để nhận diện CRLF đúng, không đổi Git config chung).

Các lệnh xác nhận chính:

```powershell
.\scripts\test.ps1 -Logger 'console;verbosity=normal'
.\scripts\test.ps1 -Project Ticketing.Catalog.Tests,Ticketing.InventoryBooking.Tests,Ticketing.Api.Tests -Logger 'console;verbosity=normal'
.\scripts\test.ps1 -Project Ticketing.Catalog.Tests -Filter 'FullyQualifiedName~ShowMapPostgresTests' -Logger 'console;verbosity=normal'
.\scripts\test.ps1 -Project Ticketing.InventoryBooking.Tests -Filter 'FullyQualifiedName~BookingBuyerConsentMigrationTests|FullyQualifiedName~AvailabilityNotifyIntegrationTests' -Logger 'console;verbosity=normal'
npm test --prefix production/frontend -- --maxWorkers=2
npm run typecheck --prefix production/frontend
npm run lint --prefix production/frontend
npm run build --prefix production/frontend
```

Log kiểm chứng cục bộ được giữ trong `.codex-scratch/show-map-*.log` (thư mục ignored), đặc biệt `show-map-affected-final.log`, `show-map-postgres-rollback-final.log`, `show-map-inventory-infrastructure-retry.log`, `show-map-frontend-final.log`, `show-map-frontend-build.log` và các log kiểm tra model.


## Trạng thái triển khai database

Đã hoàn tất sao lưu, diễn tập trên bản sao, dừng writer cũ, áp dụng migration, đối soát dữ liệu và chạy lại API/worker/frontend mới trên database ứng dụng `ticketing_dev` ngày 2026-11-29. Chi tiết số dòng, backup, migration history, audit và smoke test nằm trong [báo cáo áp dụng migration](show-map-migration-2026-11-29.md).

Còn pha contract: theo dõi vận hành ổn định và xác nhận mọi consumer đã chuyển trước khi lập migration xóa `MapVersionId`/`map_versions`. Bảng/cột legacy hiện vẫn được giữ.
