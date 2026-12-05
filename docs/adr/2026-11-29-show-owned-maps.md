# Map mẫu địa điểm và map riêng của suất diễn

Ngày: 2026-11-29. Phạm vi: triển khai mở rộng schema và chuyển ứng dụng sang map riêng; chưa thu hẹp schema cũ.

Cập nhật tương thích ngày 2026-12-05: nhánh backend/VPS giữ frontend trên `main`, nên tiếp tục phục vụ các API và snapshot ID mà frontend đó đang dùng.

## Nguồn dữ liệu

MapDefinition tiếp tục quản lý mẫu địa điểm. Catalog quản lý `show_maps`, `show_map_images`, `show_map_sections`, `show_map_seats`. Một show có tối đa một map hiện tại. JSON lưu hình học/ảnh/góc xoay; các bảng con là projection quan hệ, cùng transaction với JSON. Reader kiểm tra projection khớp JSON trước khi trả map hoặc cho gửi duyệt.

ID khu/ghế được giữ khi sao chép. Mọi khóa liên quan có ShowId, nên hai show dùng cùng mẫu không tranh cùng định danh ghế. `SeatDefinitionId` trong Inventory được giữ tên cột để giảm rủi ro migration; ý nghĩa hiện tại là SeatId của map show.

Ảnh dùng URL media nội bộ ổn định `/api/media/{id}/download`, được kiểm tra quyền truy cập/ownership. Show lưu URL, góc xoay, thứ tự riêng; thay ảnh mẫu venue không thay ảnh show. Phạm vi hiện tại có một ảnh nền, phù hợp DTO đang có.

## Quyền sửa và đồng thời

Workflow duyệt đang ở cấp Event. Vì ShowStatus hiện là Scheduled/Ongoing/Completed/Cancelled, “show Nháp” được thực thi bằng **Event.Draft + Show.Scheduled**. PendingReview cũng khóa map, phân ghế, sức chứa và JSON draft. RejectReview đưa Event về Draft và cho sửa lại; không có cờ LockedAt độc lập.

Mọi lệnh dùng thứ tự khóa venue trước event, thống nhất với gửi duyệt/chỉnh mẫu. Map có ExpectedRevision riêng, bắt đầu 1 và tăng một lần mỗi cập nhật. API map mới và endpoint configuration tăng ConfigRevision của show; configuration dùng ConfigRevision để bảo vệ cả map và phân vé trong một transaction. Request trùng revision chỉ một request thành công. Endpoint gán map-version legacy giữ ngoại lệ lịch sử được mô tả ở phần tương thích bên dưới.

Chọn lại mẫu yêu cầu revision hiện tại, gỡ allocation và liên kết khu cũ rồi thay map trong cùng transaction. Từ chối nếu show đã có inventory/order; không xóa dữ liệu bán để làm cho thao tác chạy được. Sửa map thông thường giữ liên kết còn hợp lệ, gỡ các liên kết bị ảnh hưởng bởi ghế/khu bị xóa, di chuyển hoặc tắt. Đổi venue/mode của event nháp cũng gỡ map cũ bằng cùng service.

## Hạng vé, inventory, đơn và vé

SalesMode và loại khu là hai khái niệm độc lập. Giá trị wire hiện có `GeneralAdmission = 1` biểu diễn **Unmapped** trong kế hoạch; `Mapped = 2` có section; `Unconfigured = 0` chỉ dành cho nháp. Section.Type vẫn là Ga/Seated. Giữ các giá trị này để tránh đổi nghĩa dữ liệu và client hiện hữu.

FK ghép bảo đảm ticket type/seat/section cùng show. FK allocation → ticket/section dùng unique index có cột section nullable, được khai báo bằng SQL (EF alternate key không cho phép nullable); constraint này deferrable để các thay đổi trong transaction được kiểm tra ở trạng thái cuối. Inventory provision chỉ đọc show map theo ShowId. Checkout đối chiếu show/ticket type và ghế active trong section trước khi chụp allocation.

Allocation lưu ShowId, InventoryUnitId, ordinal, nhãn và section. Partial unique index chặn hơn một allocation chưa nhả cho cùng show/ghế. Checkout nhả allocation của order hết hạn dưới khóa order, cùng transaction với order mới, kể cả khi sweeper chưa chạy. Hủy order và expiry worker cũng nhả trong transaction của luồng đó.

Phát hành vé chỉ chép snapshot allocation; kiểm tra ShowId/ordinal và idempotency `(OrderItemId, Ordinal)`. Vé GA không cần allocation. Refund hiện không tự restock inventory đã Sold, nên việc revoke cũng **không tự nhả allocation**; không được suy quyền bán lại chỉ từ Ticket.Revoked. Khi bổ sung nghiệp vụ restock sau refund, inventory + trạng thái order + ReleasedAt phải thay đổi cùng UoW và kiểm tra vé đã check-in.

## Chuyển đổi và rollback

Migration copy đúng SnapshotJson của MapVersionId đang gán, tuyệt đối không dựng lịch sử từ mẫu venue hiện tại. Giữ SourceVenueMapRevision null khi không chứng minh được revision mẫu; VersionNumber của snapshot không được suy thành revision nguồn. Preflight dừng nếu thiếu snapshot, sai show/ticket type, snapshot vé khác allocation hoặc allocation active bị trùng.

Không có runtime fallback từ show sang map venue hoặc `map_versions`: `show_maps` và projection của nó vẫn là nguồn dữ liệu cho Catalog, inventory và checkout. API mới là GET map/edit, PUT map và POST map/from-template. Alias legacy-map chỉ trả map show đã copy, không trả mẫu mutable. Startup không tự tái tạo map lịch sử từ venue.

Để frontend hiện có đọc lại đúng map sau khi lưu, backend tạo hoặc tái sử dụng snapshot bất biến thật trong `map_versions`, rồi trả `Show.MapVersionId` đó trong editor và response lưu cấu hình. Đây là bản chiếu tương thích của map show, không phải liên kết sống tới mẫu venue. `GET /api/map/versions/{versionId}` tiếp tục đọc đúng snapshot bất biến. Không tạo ID giả và không lấy map venue hiện tại khi thiếu snapshot.

Migration dữ liệu `20261205140000_ProjectShowMapLegacySnapshots` xử lý database từng chạy bản refactor trước lớp tương thích: nếu pointer bị thiếu, không hợp lệ hoặc trỏ nội dung khác map show, migration tạo snapshot bất biến mới từ đúng `show_maps.SnapshotJson` hiện có và cập nhật `shows.MapVersionId`. Snapshot tương đương đang được gán được giữ lại; bỏ qua khác biệt metadata `version`/`updatedAt` khi so sánh. Migration không sửa JSON/projection map show, không ghi đè snapshot lịch sử và không đọc mẫu venue để dựng lại dữ liệu. Số phiên bản được cấp dưới khóa bảng `map_versions`; chạy khi writer đã dừng và MapDefinition đã migrate trước Catalog. `Down` giữ dữ liệu/pointer đã sửa vì đây là bản chiếu tương thích, không thu hẹp schema.

Endpoint `POST /api/catalog/shows/{id}/map-version` tiếp tục trả 200 cho client cũ. Handler kiểm tra phạm vi quyền, trạng thái sửa được và inventory/order trước khi chép snapshot đã chọn vào map riêng của show. Các revision, liên kết ghế và provenance vẫn được quản lý theo mô hình show map. Client mới nên dùng API map show có revision tường minh.

Endpoint legacy này tăng revision map khi nội dung được chép nhưng giữ nguyên `ConfigRevision`, theo hợp đồng cũ vì client không đồng bộ giá trị đó sau khi gán. Nó không nhận `ExpectedRevision` và không cung cấp cùng mức phát hiện bản sửa cũ như API map/configuration mới; không dùng nó cho client mới hoặc luồng sửa có optimistic concurrency. Các kiểm tra quyền, Draft, inventory/order, media và khóa venue → event vẫn được áp dụng. PendingReview tiếp tục khóa cấu trúc theo mô hình mới.

Contract mở rộng được mô tả tại [OpenAPI show-map](../api/openapi-show-maps.yaml). File `docs/api/openapi.yaml` và client TypeScript sinh từ nó giữ nguyên theo `main` để không đổi frontend hoặc làm lệch bước `check:api` hiện có. Khi frontend chuyển sang API mới, cần hợp nhất contract và sinh lại client trong một thay đổi riêng.

Snapshot tương thích được ghi qua context MapDefinition riêng, nên một giao dịch Catalog thất bại có thể để lại snapshot chưa được show tham chiếu. Pointer và map show chỉ được công bố khi giao dịch Catalog hoàn thành; không tự xóa snapshot lịch sử đang được tham chiếu. Việc dọn snapshot mồ côi cần quy trình riêng có đối soát tham chiếu.

Các bảng/cột legacy vẫn được giữ để đối chiếu. Dừng writer/binary cũ trước khi chuyển ứng dụng, chạy migration theo bootstrap, rồi lưu kết quả `scripts/audit_show_map_split.sql`. Chỉ thực hiện pha contract sau khi đối chiếu dữ liệu và tất cả consumer đã chuyển. Downgrade schema Booking dừng rõ nếu writer mới đã ghi allocation không có MapVersionId; không tạo ID giả để làm rollback thành công.

Database còn ở trước gate `20260925153000_GatePublishedMapBackfill` phải được kiểm tra và backfill các show offline đã công bố bằng snapshot lịch sử đã xác minh trước khi nâng cấp. Không còn tự chạy backfill từ venue lúc startup, và không bỏ gate hoặc tự dùng mẫu venue hiện tại để lấp dữ liệu lịch sử còn thiếu. Preflight thiếu snapshot hoặc xung đột dữ liệu dừng migration để người vận hành xử lý trên bản sao đã sao lưu.

Giữ schema mở rộng không đủ để bảo đảm chạy lại binary cũ: writer mới có thể đã tạo allocation không có `MapVersionId`, còn consumer cũ chưa hiểu nguồn map và vòng đời allocation mới. Sau khi mở ghi trên release mới, ưu tiên sửa tiếp bằng release tương thích; phương án phục hồi cần backup đã diễn tập và đánh giá dữ liệu phát sinh sau cutover. Không mặc định rollback binary/schema an toàn chỉ vì bảng legacy vẫn còn.

## Kiểm chứng

Các test mới bao phủ bản sao/ảnh độc lập, revision 1, Draft/PendingReview/reject, thay mẫu gỡ liên kết, projection lệch JSON, nhân bản event, lưu cùng revision, khóa với publish, FK sai show/section, chuyển/đánh số lại ghế và backfill legacy có dữ liệu. Backend chạy bằng `scripts/test.ps1`, mỗi suite một process. Kết quả thực thi cuối cùng được ghi trong báo cáo cùng ngày.
