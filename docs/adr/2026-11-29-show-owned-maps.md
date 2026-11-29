# Map mẫu địa điểm và map riêng của suất diễn

Ngày: 2026-11-29. Phạm vi: triển khai mở rộng schema và chuyển ứng dụng sang map riêng; chưa thu hẹp schema cũ.

## Nguồn dữ liệu

MapDefinition tiếp tục quản lý mẫu địa điểm. Catalog quản lý `show_maps`, `show_map_images`, `show_map_sections`, `show_map_seats`. Một show có tối đa một map hiện tại. JSON lưu hình học/ảnh/góc xoay; các bảng con là projection quan hệ, cùng transaction với JSON. Reader kiểm tra projection khớp JSON trước khi trả map hoặc cho gửi duyệt.

ID khu/ghế được giữ khi sao chép. Mọi khóa liên quan có ShowId, nên hai show dùng cùng mẫu không tranh cùng định danh ghế. `SeatDefinitionId` trong Inventory được giữ tên cột để giảm rủi ro migration; ý nghĩa hiện tại là SeatId của map show.

Ảnh dùng URL media nội bộ ổn định `/api/media/{id}/download`, được kiểm tra quyền truy cập/ownership. Show lưu URL, góc xoay, thứ tự riêng; thay ảnh mẫu venue không thay ảnh show. Phạm vi hiện tại có một ảnh nền, phù hợp DTO đang có.

## Quyền sửa và đồng thời

Workflow duyệt đang ở cấp Event. Vì ShowStatus hiện là Scheduled/Ongoing/Completed/Cancelled, “show Nháp” được thực thi bằng **Event.Draft + Show.Scheduled**. PendingReview cũng khóa map, phân ghế, sức chứa và JSON draft. RejectReview đưa Event về Draft và cho sửa lại; không có cờ LockedAt độc lập.

Mọi lệnh dùng thứ tự khóa venue trước event, thống nhất với gửi duyệt/chỉnh mẫu. Map có ExpectedRevision riêng, bắt đầu 1 và tăng một lần mỗi cập nhật. Thay map hoặc vé tăng ConfigRevision của show; endpoint configuration dùng ConfigRevision để bảo vệ cả map và phân vé trong một transaction. Request trùng revision chỉ một request thành công.

Chọn lại mẫu yêu cầu revision hiện tại, gỡ allocation và liên kết khu cũ rồi thay map trong cùng transaction. Từ chối nếu show đã có inventory/order; không xóa dữ liệu bán để làm cho thao tác chạy được. Sửa map thông thường giữ liên kết còn hợp lệ, gỡ các liên kết bị ảnh hưởng bởi ghế/khu bị xóa, di chuyển hoặc tắt. Đổi venue/mode của event nháp cũng gỡ map cũ bằng cùng service.

## Hạng vé, inventory, đơn và vé

SalesMode và loại khu là hai khái niệm độc lập. Giá trị wire hiện có `GeneralAdmission = 1` biểu diễn **Unmapped** trong kế hoạch; `Mapped = 2` có section; `Unconfigured = 0` chỉ dành cho nháp. Section.Type vẫn là Ga/Seated. Giữ các giá trị này để tránh đổi nghĩa dữ liệu và client hiện hữu.

FK ghép bảo đảm ticket type/seat/section cùng show. FK allocation → ticket/section dùng unique index có cột section nullable, được khai báo bằng SQL (EF alternate key không cho phép nullable); constraint này deferrable để các thay đổi trong transaction được kiểm tra ở trạng thái cuối. Inventory provision chỉ đọc show map theo ShowId. Checkout đối chiếu show/ticket type và ghế active trong section trước khi chụp allocation.

Allocation lưu ShowId, InventoryUnitId, ordinal, nhãn và section. Partial unique index chặn hơn một allocation chưa nhả cho cùng show/ghế. Checkout nhả allocation của order hết hạn dưới khóa order, cùng transaction với order mới, kể cả khi sweeper chưa chạy. Hủy order và expiry worker cũng nhả trong transaction của luồng đó.

Phát hành vé chỉ chép snapshot allocation; kiểm tra ShowId/ordinal và idempotency `(OrderItemId, Ordinal)`. Vé GA không cần allocation. Refund hiện không tự restock inventory đã Sold, nên việc revoke cũng **không tự nhả allocation**; không được suy quyền bán lại chỉ từ Ticket.Revoked. Khi bổ sung nghiệp vụ restock sau refund, inventory + trạng thái order + ReleasedAt phải thay đổi cùng UoW và kiểm tra vé đã check-in.

## Chuyển đổi và rollback

Migration copy đúng SnapshotJson của MapVersionId đang gán, tuyệt đối không dựng lịch sử từ mẫu venue hiện tại. Giữ SourceVenueMapRevision null khi không chứng minh được revision mẫu; VersionNumber của snapshot không được suy thành revision nguồn. Preflight dừng nếu thiếu snapshot, sai show/ticket type, snapshot vé khác allocation hoặc allocation active bị trùng.

Không còn runtime fallback từ show sang map_versions hoặc map venue. Endpoint map-version trả 410; API mới là GET map/edit, PUT map và POST map/from-template. Alias legacy-map chỉ trả map show đã copy, không trả mẫu mutable. Startup không tự tái tạo map lịch sử từ venue.

Các bảng/cột legacy vẫn được giữ để đối chiếu. Dừng writer/binary cũ trước khi chuyển ứng dụng, chạy migration theo bootstrap, rồi lưu kết quả `scripts/audit_show_map_split.sql`. Chỉ thực hiện pha contract sau khi đối chiếu dữ liệu và tất cả consumer đã chuyển. Downgrade schema Booking dừng rõ nếu writer mới đã ghi allocation không có MapVersionId; không tạo ID giả để làm rollback thành công. Trước pha contract, ưu tiên rollback binary trên schema mở rộng.

## Kiểm chứng

Các test mới bao phủ bản sao/ảnh độc lập, revision 1, Draft/PendingReview/reject, thay mẫu gỡ liên kết, projection lệch JSON, nhân bản event, lưu cùng revision, khóa với publish, FK sai show/section, chuyển/đánh số lại ghế và backfill legacy có dữ liệu. Backend chạy bằng `scripts/test.ps1`, mỗi suite một process. Kết quả thực thi cuối cùng được ghi trong báo cáo cùng ngày.
