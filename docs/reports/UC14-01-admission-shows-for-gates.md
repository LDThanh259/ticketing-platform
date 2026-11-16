# UC14-01 — Xem suất diễn để cấu hình vận hành cổng

## 1. Tóm tắt chức năng

Người có quyền quản lý phân công Admission xem các suất của một event thuộc organization đang chọn để chuẩn bị cấu hình cổng và nhân sự. API xác thực MFA, kiểm tra permission theo organization rồi đọc event cùng các quan hệ Catalog cần thiết. Kết quả chỉ gồm thông tin event và danh sách show; không ghi dữ liệu, không mở transaction và không khóa dòng. Event ngoài organization hoặc không tồn tại đều được xử lý như không tìm thấy.

## 2. Đặc tả use case

| Thuộc tính | Nội dung |
|---|---|
| UC ID | UC14-01 |
| UC Name | Xem suất diễn để cấu hình vận hành cổng |
| Description | Lấy danh sách suất thuộc event trong organization hiện hành. |
| Actor(s) | Quản trị viên/nhân viên organization có admission.assignment.manage. |
| Priority | Must have |
| Trigger | GET /api/catalog/events/{id:guid}/admission-shows |
| Pre-Condition(s) | - Đã đăng nhập và hoàn tất MFA.<br>- Gửi X-Organization-Id hợp lệ.<br>- Có quyền admission.assignment.manage trong organization. |
| Post-Condition(s) | - Trả event và các show.<br>- Không thay đổi dữ liệu. |
| Basic Flow | 1. Client gửi event ID và organization context.<br>2. API kiểm tra MFA và permission.<br>3. Catalog đọc event aggregate theo ID.<br>4. API xác nhận Event.OrganizationId bằng organization hiện hành.<br>5. API trả eventId, eventTitle và các show gồm ID, thời điểm bắt đầu/kết thúc, trạng thái. |
| Alternative Flow | - Event có thể chưa có show; trả danh sách rỗng.<br>- Event không thuộc organization hoặc không tồn tại; trả 404 để không tiết lộ tài nguyên ngoài phạm vi. |
| Exception Flow | - Thiếu đăng nhập/MFA hoặc permission: 401/403 theo pipeline authorization.<br>- Organization context thiếu/không hợp lệ: từ chối truy cập.<br>- Lỗi truy vấn: lỗi hệ thống chung, không có thay đổi để rollback. |
| Business Rule(s) | - Scope organization lấy từ X-Organization-Id, không lấy từ request body.<br>- Event phải thuộc organization hiện tại.<br>- API đọc aggregate nên ORM nạp toàn bộ mapped columns của event, category assignments/categories, shows và ticket types; response chỉ dùng một phần. |
| Non-Functional Requirement | - Dùng AsSplitQuery để đọc navigation graph.<br>- Đọc không tracking, không transaction tường minh và không row lock.<br>- Authorization có thể dùng cache; số truy vấn Identity vật lý mỗi request phụ thuộc trạng thái cache. |

## 3. Sequence diagram

![UC14-01 — Xem suất diễn để cấu hình vận hành cổng](../diagrams/sequence/by-usecase/seq-UC14-01.png)

File chỉnh sửa: [seq-UC14-01.drawio](../diagrams/sequence/by-usecase/seq-UC14-01.drawio).

## 4. Bảng dữ liệu liên quan

Schema PostgreSQL trong module Catalog. GetEventByIdAsync nạp toàn bộ entity trong graph; các bảng dưới đây chỉ được đọc.

### public.events

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID event | PK, NOT NULL |
| Title | varchar(300) | Tên event | NOT NULL |
| Description | varchar(4000) NULL | Mô tả | NULL |
| Category | varchar(100) NULL | Category legacy | NULL |
| Mode | varchar(32) | Hình thức tổ chức | NOT NULL; enum dạng chuỗi |
| VenueId | uuid NULL | ID venue | NULL; không có FK trong mapping event |
| BannerMediaId | uuid NULL | ID banner | NULL; không có FK trong mapping event |
| BannerMobileMediaId | uuid NULL | ID banner mobile | NULL; không có FK trong mapping event |
| DeliveryMode | varchar(32) NULL | Hình thức giao vé | NULL |
| RefundPolicy | varchar(32) NULL | Chính sách hoàn vé | NULL |
| SupportContactName | varchar(300) NULL | Tên liên hệ hỗ trợ | NULL |
| SupportContactPhone | varchar(50) NULL | Điện thoại hỗ trợ | NULL |
| SeoKeywords | varchar(500) NULL | Từ khóa SEO | NULL |
| BankName | varchar(200) NULL | Ngân hàng | NULL |
| BankAccountNumber | varchar(100) NULL | Số tài khoản | NULL |
| BankAccountHolder | varchar(300) NULL | Chủ tài khoản | NULL |
| BankBranch | varchar(300) NULL | Chi nhánh ngân hàng | NULL |
| OrganizerName | varchar(300) NULL | Tên ban tổ chức | NULL |
| OrganizerInfo | varchar(1000) NULL | Thông tin ban tổ chức | NULL |
| OrganizerLogoMediaId | uuid NULL | ID logo | NULL; không có FK trong mapping event |
| Currency | varchar(10) | Tiền tệ | NOT NULL; mặc định USD |
| OrganizerId | uuid | ID organizer | NOT NULL; index |
| OrganizationId | uuid | ID organization | NOT NULL; index; dùng kiểm tra scope |
| StartAt | timestamptz | Bắt đầu event | NOT NULL; index cùng Status |
| EndAt | timestamptz | Kết thúc event | NOT NULL |
| Status | varchar(32) | Trạng thái event | NOT NULL; enum dạng chuỗi |
| IsFeatured | boolean | Event nổi bật | NOT NULL; mặc định false |
| ApprovedAt | timestamptz NULL | Thời điểm duyệt | NULL |
| CancelReason | varchar(1000) NULL | Lý do hủy/từ chối | NULL |
| CreatedAt | timestamptz | Thời điểm tạo | NOT NULL |
| UpdatedAt | timestamptz | Thời điểm cập nhật | NOT NULL |

### public.event_category_assignments và public.event_categories

| Bảng/cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| event_category_assignments.EventId | uuid | Event được gán | PK ghép; FK → events.Id, CASCADE |
| event_category_assignments.CategoryId | uuid | Category được gán | PK ghép; FK → event_categories.Id, CASCADE |
| event_categories.Id | uuid | ID category | PK |
| event_categories.Slug | varchar(100) | Mã category | NOT NULL, UNIQUE |
| event_categories.Name | varchar(200) | Tên category | NOT NULL |
| event_categories.IsActive | boolean | Đang sử dụng | NOT NULL |
| event_categories.SortOrder | integer | Thứ tự | NOT NULL; index cùng IsActive |
| event_categories.CreatedAt | timestamptz | Thời điểm tạo | NOT NULL |
| event_categories.UpdatedAt | timestamptz | Thời điểm sửa | NOT NULL |

### public.shows

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID show | PK |
| EventId | uuid | Event cha | NOT NULL; FK → events.Id; index |
| StartAt | timestamptz | Bắt đầu show | NOT NULL |
| EndAt | timestamptz | Kết thúc show | NOT NULL |
| Status | varchar(32) | Trạng thái | NOT NULL; enum dạng chuỗi |
| MapVersionId | uuid NULL | Map version | NULL; không có FK trong mapping Catalog |
| CreatedAt | timestamptz | Thời điểm tạo | NOT NULL |
| UpdatedAt | timestamptz | Thời điểm sửa | NOT NULL |

### public.ticket_types

| Tên cột | Kiểu dữ liệu | Mô tả | Ràng buộc |
|---|---|---|---|
| Id | uuid | ID ticket type | PK |
| ShowId | uuid | Show sở hữu | NOT NULL; FK → shows.Id; index |
| SeatMapSectionId | uuid NULL | Section ghế | NULL; index; UNIQUE cùng ShowId |
| Name | varchar(200) | Tên hạng vé | NOT NULL |
| Price | numeric(18,2) | Giá | NOT NULL |
| Capacity | integer | Sức chứa | NOT NULL |
| MinPerOrder | integer | Tối thiểu mỗi order | NOT NULL |
| MaxPerOrder | integer | Tối đa mỗi order | NOT NULL |
| Description | varchar(1000) NULL | Mô tả | NULL |
| ImageMediaId | uuid NULL | ID ảnh | NULL; không có FK trong mapping Catalog |
| SaleStartAt | timestamptz | Mở bán | NOT NULL |
| SaleEndAt | timestamptz | Đóng bán | NOT NULL |
| Status | varchar(32) | Trạng thái | NOT NULL; enum dạng chuỗi |
| Revision | integer | Revision | NOT NULL; mặc định 1 |
| CreatedAt | timestamptz | Thời điểm tạo | NOT NULL |
| UpdatedAt | timestamptz | Thời điểm sửa | NOT NULL |

Quan hệ: event 1—N shows; show 1—N ticket types; event N—N categories qua event_category_assignments. Authorization tham chiếu organization membership và quyền Identity; truy vấn vật lý có thể được phục vụ từ cache.

## 5. Mapping hành động người dùng và database

### 5.1 Xem show của event → GET /api/catalog/events/{id:guid}/admission-shows

- Handler: EventsController.GetAdmissionShows.
- Access: MFA (PrivilegedMfa), X-Organization-Id, quyền admission.assignment.manage.
- Request: event GUID trong route; không có body.
- Response: eventId, eventTitle, items[] với showId, startAt, endAt, status.
- Lỗi: 401/403 theo authorization; 404 khi event không tồn tại hoặc khác organization.
- SQL tương đương: đọc events theo Id, sau đó split-read event_category_assignments + event_categories, shows và ticket_types; kiểm tra OrganizationId trong aggregate. Không đọc venues hay media metadata.
- Transaction/lock/rollback: SELECT only; không transaction tường minh, không khóa, không DML; lỗi không để lại thay đổi.
