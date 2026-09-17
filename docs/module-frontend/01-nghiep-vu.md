# Frontend — nghiệp vụ

> Phạm vi: chỉ đối chiếu mã nguồn trong `production/` tại commit `ebf425424117de0351df03be4ae81bc877f469ce`. Tài liệu ngoài production chỉ là nguồn yêu cầu hoặc lịch sử. Không có build/test/runtime được chạy trong đợt audit tĩnh này.

## Mục tiêu và ranh giới

**Actor:** Khách, người mua, ban tổ chức và quản trị viên

**Mục tiêu:** Cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Phụ thuộc:** React 18, TypeScript, Vite 5, Konva/react-konva, React Router 6, SignalR client 8; API/BFF.

**Rủi ro chi phối:** Trang chủ trộn dữ liệu mock; viewer chưa nối checkout; kiểm thử UI hiện chưa được tái chạy.

**Kết luận production-ready:** Chưa. Nhóm này còn 1 chức năng P0 và 1 chức năng chưa triển khai; phải đóng các gate trong tài liệu triển khai và gắn bằng chứng runtime hiện tại trước go-live.

## Danh mục chức năng

| ID | Chức năng | Ưu tiên | Trạng thái nguồn |
|---|---|---:|---|
| [FRONTEND-001](#FRONTEND-001) | Routing và bảo vệ trang | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-002](#FRONTEND-002) | Trang chủ và phân nhóm sự kiện | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT (đã cập nhật 2026-09-17: Home chỉ render API thật, không merge mock — xem [report](../reports/2026-09-17-FRONTEND-public-catalog-detail.md)) |
| [FRONTEND-003](#FRONTEND-003) | Tìm kiếm và lọc danh mục | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-004](#FRONTEND-004) | Chi tiết sự kiện và rich text | P0 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-005](#FRONTEND-005) | Tạo sự kiện qua wizard | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-006](#FRONTEND-006) | Sửa lịch và hạng vé trong wizard | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-007](#FRONTEND-007) | Danh sách sự kiện của organizer | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-008](#FRONTEND-008) | Vẽ polygon và chỉnh khu vực | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-009](#FRONTEND-009) | Chỉnh hàng và layout ghế | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-010](#FRONTEND-010) | Upload và xoay ảnh nền map | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-011](#FRONTEND-011) | Lưu map và liên kết hạng vé | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-012](#FRONTEND-012) | Nhập và xuất JSON map | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-013](#FRONTEND-013) | Viewer sơ đồ và chọn khu vực | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-014](#FRONTEND-014) | Đồng bộ availability và reconnect | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-015](#FRONTEND-015) | Đăng nhập và phiên BFF trên SPA | P1 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-016](#FRONTEND-016) | Quản trị tài khoản | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-017](#FRONTEND-017) | Quản trị vai trò | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-018](#FRONTEND-018) | Quản trị quyền | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-019](#FRONTEND-019) | Quản trị quyền thành viên tổ chức | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-020](#FRONTEND-020) | Tra cứu audit trên SPA | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-021](#FRONTEND-021) | Quản lý thông báo trên SPA | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-022](#FRONTEND-022) | Quản lý template trên SPA | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-023](#FRONTEND-023) | Cấu hình nhận thông báo trên SPA | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-024](#FRONTEND-024) | Quản lý thiết bị trên SPA | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |
| [FRONTEND-025](#FRONTEND-025) | Dashboard doanh thu và báo cáo organizer | P1 | CHƯA TRIỂN KHAI |
| [FRONTEND-026](#FRONTEND-026) | Trang theme mẫu và template nguồn | P2 | TRIỂN KHAI DỞ DANG/THIẾU SÓT |

<a id="FRONTEND-001"></a>
## FRONTEND-001 — Routing và bảo vệ trang

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần routing và bảo vệ trang để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Khớp URL bằng React Router.
2. Render public/admin/organizer layout tương ứng.
3. ProtectedRoute kiểm tra session và điều hướng login.
4. Lazy load page và error boundary.
5. Backend vẫn xác minh quyền cho mỗi request.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Route /catalog bị comment nhưng EventDetailPage có navigate('/catalog'); fallback đưa người dùng về home; frontend guard không thay thế server auth.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [main.tsx](F:/Learn/ticketing-platform/production/frontend/src/main.tsx:8) — `App (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-002"></a>
## FRONTEND-002 — Trang chủ và phân nhóm sự kiện

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần trang chủ và phân nhóm sự kiện để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải danh mục public.
2. Chia nhóm danh mục/thời gian.
3. Áp tìm kiếm UI.
4. Render card và điều hướng event ID thật.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- (Đã xử lý 2026-09-17) Home không còn merge mock; toàn bộ section render dữ liệu API thật, nhóm theo category từ server. Mock chỉ còn ở component marketing không gắn dữ liệu sự kiện và không được mount.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [HomePage.tsx](F:/Learn/ticketing-platform/production/frontend/src/home/HomePage.tsx:41) — `HomePage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-003"></a>
## FRONTEND-003 — Tìm kiếm và lọc danh mục

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần tìm kiếm và lọc danh mục để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhập query/danh mục/thời gian.
2. Gọi danh mục public và áp lọc phù hợp.
3. Hiển thị kết quả hoặc trạng thái rỗng.
4. Mở event tương ứng.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- (Đã cập nhật 2026-09-17) Route /catalog đã mount; filter/paging/q/category/from/to/page/pageSize chạy client-side vì BE chưa hỗ trợ query server — giới hạn 500 sự kiện sau tải toàn bộ, ghi rõ trong UI. Cần BE thêm paging/search server-side.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CatalogPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/catalog/CatalogPage.tsx:19) — `CatalogPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-004"></a>
## FRONTEND-004 — Chi tiết sự kiện và rich text

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần chi tiết sự kiện và rich text để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải event public theo ID.
2. Tải venue/map/media best-effort.
3. Render mô tả đã làm sạch và lịch show.
4. Chọn show để cập nhật ticket types.
5. Hiển thị lỗi404 riêng event không public.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- (Đã cập nhật 2026-09-17) FE không còn dùng dangerouslySetInnerHTML cho dữ liệu API; description render qua SafeDescription (DOMParser + tag allowlist, loại mọi attribute/link). 404 riêng cho event không public/not found đã có. Backend vẫn lưu description chưa sanitize — cần sanitize server-side + API test stored-XSS (xem open items trong report).

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [EventDetailPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/catalog/EventDetailPage.tsx:33) — `EventDetailPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-005"></a>
## FRONTEND-005 — Tạo sự kiện qua wizard

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần tạo sự kiện qua wizard để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate từng bước và upload banner.
2. Tạo/cập nhật venue.
3. Tạo event nháp.
4. Lưu từng show và ticket type.
5. Nếu submit gọi submit event.
6. Giữ ID đã tạo để retry phần lỗi, hiển thị trạng thái thực.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Chuỗi request không atomic; sau lưu nháp event mới không chuyển sang editingEventId, retry có nguy cơ tạo event/show trùng.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CreateEventPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/createEvent/CreateEventPage.tsx:265) — `saveEvent (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-006"></a>
## FRONTEND-006 — Sửa lịch và hạng vé trong wizard

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần sửa lịch và hạng vé trong wizard để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nạp event owner gồm show/ticket IDs.
2. Theo dõi trường lịch và hạng vé thay đổi.
3. Gửi API update từng thực thể draft.
4. Nhận DTO sau lưu và render lại.
5. Báo cụ thể phần lỗi.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- if(!editingEventId) bao toàn bộ createShow/createTicketType; khi edit dữ liệu show/ticket trên form không được persist.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [CreateEventPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/createEvent/CreateEventPage.tsx:265) — `saveEvent (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-007"></a>
## FRONTEND-007 — Danh sách sự kiện của organizer

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần danh sách sự kiện của organizer để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Đọc session và quyền read.own.
2. Tải events/mine.
3. Hiển thị status và actions phù hợp.
4. Chọn edit/map/submit/cancel.
5. Refresh dữ liệu sau action.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có UI/API thật nhưng trạng thái pending review chưa có admin review hoàn chỉnh.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MyEventsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/organizer/MyEventsPage.tsx:36) — `MyEventsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-008"></a>
## FRONTEND-008 — Vẽ polygon và chỉnh khu vực

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần vẽ polygon và chỉnh khu vực để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Organizer mở event có venue.
2. Chọn Draw và đặt tối thiểu3đỉnh.
3. Enter hoàn tất/Escape hủy.
4. Kéo anchor để sửa; select/pan không làm đổi polygon ngoài ý muốn.
5. Đánh dirty và lưu request sections.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Editor có draw/select/pan; backend ownership/version vẫn thiếu, preview không chứng minh bán vé.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:621) — `handleStageClick (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-009"></a>
## FRONTEND-009 — Chỉnh hàng và layout ghế

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần chỉnh hàng và layout ghế để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Nhập nhãn hàng/số ghế.
2. Sinh hoặc dùng danh sách seats chi tiết.
3. Toggle IsActive và tọa độ ghế thêm tay.
4. Tính capacity bằng ghế active.
5. Lưu stable IDs/SeatNumber.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Đã có detailed seats; preview panel dựng row seatCount và có thể không phản ánh đủ tọa độ/disabled seats như dữ liệu thật.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:1196) — `ZoneFormCard (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-010"></a>
## FRONTEND-010 — Upload và xoay ảnh nền map

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần upload và xoay ảnh nền map để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Chọn file ảnh.
2. Upload Media.
3. Lưu URL tương đối theo asset.
4. Xoay ảnh90độ cùng transform tọa độ polygon.
5. Save rotation và reload viewer.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Code có rotation và media API; bảo vệ upload/asset và version map chưa đủ.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:454) — `handleBgFile (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-011"></a>
## FRONTEND-011 — Lưu map và liên kết hạng vé

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần lưu map và liên kết hạng vé để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Validate tổng capacity.
2. Lưu map.
3. Gửi thay đổi ticketType section.
4. Reload IDs server.
5. Chỉ xóa dirty của phần lưu thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- pendingRelinksRef.clear và setDirty(false) chạy dù có relinkFailures; mất yêu cầu retry liên kết lỗi.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:487) — `saveMap (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-012"></a>
## FRONTEND-012 — Nhập và xuất JSON map

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần nhập và xuất json map để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Export phiên bản schema và hình học hiện tại.
2. Người dùng import file.
3. Validate version, số lượng, kiểu dữ liệu và tọa độ.
4. Preview thay đổi rồi cập nhật draft state.
5. Save qua API bình thường.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có import/export local; chưa có map version publication; nhập JSON không thay thế validate backend.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [MapEditorPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/MapEditorPage.tsx:559) — `exportJson (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-013"></a>
## FRONTEND-013 — Viewer sơ đồ và chọn khu vực

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần viewer sơ đồ và chọn khu vực để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Render map venue.
2. Zoom/pan và legend text.
3. Chọn section để highlight hạng vé tương ứng.
4. Hiển thị capacity/giá từ Catalog.
5. Giữ chọn UI tách khỏi trạng thái Held server.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Viewer chỉ chọn khu vực; chưa có public hold/checkout nên không tạo đặt vé thật.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [VenueSeatingMapView.tsx](F:/Learn/ticketing-platform/production/frontend/src/map/VenueSeatingMapView.tsx:21) — `VenueSeatingMapView (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-014"></a>
## FRONTEND-014 — Đồng bộ availability và reconnect

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần đồng bộ availability và reconnect để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Tải snapshot.
2. Subscribe show.
3. Áp batch có version mới cho mỗi target.
4. Gap/malformed/reconnect tải snapshot lại.
5. Đổi show không áp event cũ.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Client có SignalR/SSE fallback; chưa thấy wiring client vào EventDetailPage/VenueSeatingMapView; chuỗi snapshot trước subscribe có cửa sổ bỏ lỡ.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [availabilityRealtime.ts](F:/Learn/ticketing-platform/production/frontend/src/shared/realtime/availabilityRealtime.ts:151) — `AvailabilitySignalRClient (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-015"></a>
## FRONTEND-015 — Đăng nhập và phiên BFF trên SPA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần đăng nhập và phiên bff trên spa để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Lấy session cùng credentials.
2. Guest chỉ xem phần public.
3. Login chuyển BFF/OIDC.
4. Callback reload session và permissions.
5. Logout POST cùng CSRF và xóa state UI.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Có auth provider; chưa có runtime checkpoint của multi-tab logout và token rotation trong audit.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [auth.tsx](F:/Learn/ticketing-platform/production/frontend/src/shared/auth.tsx:53) — `AuthProvider (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-016"></a>
## FRONTEND-016 — Quản trị tài khoản

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản trị tài khoản để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [UsersPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/users/UsersPage.tsx:37) — `UsersPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-017"></a>
## FRONTEND-017 — Quản trị vai trò

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản trị vai trò để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [RolesPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/roles/RolesPage.tsx:29) — `RolesPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-018"></a>
## FRONTEND-018 — Quản trị quyền

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản trị quyền để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [PermissionsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/permissions/PermissionsPage.tsx:18) — `PermissionsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-019"></a>
## FRONTEND-019 — Quản trị quyền thành viên tổ chức

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản trị quyền thành viên tổ chức để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [OrgMembersPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/orgs/OrgMembersPage.tsx:7) — `OrgMembersPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-020"></a>
## FRONTEND-020 — Tra cứu audit trên SPA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần tra cứu audit trên spa để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [AuditLogsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/audit/AuditLogsPage.tsx:32) — `AuditLogsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-021"></a>
## FRONTEND-021 — Quản lý thông báo trên SPA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản lý thông báo trên spa để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [NotificationsPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/NotificationsPage.tsx:25) — `NotificationsPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-022"></a>
## FRONTEND-022 — Quản lý template trên SPA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản lý template trên spa để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [TemplatesPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/TemplatesPage.tsx:12) — `TemplatesPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-023"></a>
## FRONTEND-023 — Cấu hình nhận thông báo trên SPA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần cấu hình nhận thông báo trên spa để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [PreferencesPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/PreferencesPage.tsx:18) — `PreferencesPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-024"></a>
## FRONTEND-024 — Quản lý thiết bị trên SPA

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần quản lý thiết bị trên spa để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Kiểm tra permission theo session.
2. Tải dữ liệu qua apiClient.v2/các client hiện có.
3. Render form hoặc danh sách.
4. Validate và gửi thay đổi với CSRF.
5. Render response hoặc lỗi cụ thể; refresh khi thành công.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Trang tồn tại nhưng cần kiểm chứng permission/API và các lỗi contract của module tương ứng; kiểm tra UI không đủ chứng minh backend an toàn.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [DeviceTokensPage.tsx](F:/Learn/ticketing-platform/production/frontend/src/admin/notification/DeviceTokensPage.tsx:11) — `DeviceTokensPage (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-025"></a>
## FRONTEND-025 — Dashboard doanh thu và báo cáo organizer

**Trạng thái:** [CHƯA TRIỂN KHAI].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần dashboard doanh thu và báo cáo organizer để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Xác thực tenant/event scope.
2. Query orders Paid và checkins đã commit.
3. Tổng gross=sum AmountMinor của Paid theo cửa sổ UTC.
4. Hiển thị count/status/currency và asOf.
5. Export CSV có quyền riêng và audit.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- Dashboard theme/charts dùng dữ liệu mẫu; chưa có reporting API từ orders/payment/checkin.

**Dữ liệu vào**

eventId UUID; from/to UTC bắt buộc, from<to, tối đa366ngày.

**Dữ liệu ra**

200 {grossAmountMinor,currency:'VND',paidOrders,soldTickets,checkedIn,asOf};403/404.

**Đối chiếu nguồn.** Production chưa có đường xử lý hoàn chỉnh. Luồng chuẩn và contract là đặc tả mục tiêu; tệp được dẫn là điểm tích hợp dự kiến hoặc mô hình nền. Nguồn chính: [index.tsx](F:/Learn/ticketing-platform/production/frontend/src/views/admin/default/index.tsx:1) — `Task<OrganizerReport> GetOrganizerReportAsync(Guid eventId, DateTime fromUtc, DateTime toUtc, Guid actorId, CancellationToken ct)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.

<a id="FRONTEND-026"></a>
## FRONTEND-026 — Trang theme mẫu và template nguồn

**Trạng thái:** [TRIỂN KHAI DỞ DANG/THIẾU SÓT].

**User story.** Với vai trò khách, người mua, ban tổ chức và quản trị viên, tôi cần trang theme mẫu và template nguồn để cung cấp SPA cho khám phá, quản trị sự kiện, bản đồ và danh tính.

**Điều kiện trước.** Phiên, quyền và tenant phải được xác định từ máy chủ; dữ liệu tham chiếu phải tồn tại và ở trạng thái cho phép. Với chức năng đề xuất, migration và contract phải được triển khai trước khi mở route/worker.

**Luồng chuẩn**

1. Định tuyến trang dashboard/data-tables/marketplace/profile/rtl/theme-lab.
2. Render các component theme.
3. Tách dữ liệu mẫu khỏi các màn hình nghiệp vụ.
4. Không dùng số mẫu làm báo cáo vận hành.

**Ngoại lệ và quy tắc**

- Lỗi nghiệp vụ phải dùng mã ổn định trong Problem Details; không lộ exception nội bộ.
- src_template là tài liệu/theme tham khảo; một số src/views vẫn mount sample data trong admin.

**Dữ liệu vào**

Không có contract đầu vào hoàn chỉnh trong production hiện tại.

**Dữ liệu ra**

Không có contract đầu ra hoàn chỉnh trong production hiện tại.

**Đối chiếu nguồn.** Production có đường xử lý tại nguồn được dẫn. Trạng thái vẫn là “TRIỂN KHAI DỞ DANG/THIẾU SÓT” vì audit tĩnh phát hiện thiếu sót hoặc chưa tái chạy acceptance trên snapshot này; đây chưa phải xác nhận production-ready. Nguồn chính: [routes.ts](F:/Learn/ticketing-platform/production/frontend/src/routes.ts:1) — `routes (hàm/component TypeScript; xem nguồn)` (điểm tích hợp/chữ ký đề xuất).

**Tiêu chí chấp nhận tối thiểu.** Happy path đúng actor; từ chối thiếu quyền; validate biên dữ liệu; cùng yêu cầu lặp không tạo tác dụng phụ ngoài contract; lỗi không làm rò dữ liệu/secret; kiểm chứng transaction và concurrency nếu có ghi dữ liệu.
