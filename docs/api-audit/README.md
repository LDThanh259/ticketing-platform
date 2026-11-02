# Rà soát API backend

Bộ tài liệu này mô tả trực tiếp chức năng và hành vi API đã đọc được trong backend: route gọi handler/service nào, dữ liệu đầu vào/đầu ra, quyền truy cập, các thay đổi dữ liệu và side effect. Đường dẫn và số dòng trong từng báo cáo là dấu vết để đối chiếu với phiên bản mã nguồn tương ứng; phần mô tả vẫn được viết để có thể đọc độc lập khi không có quyền mở repository.

Rà soát tĩnh mã trong `production/backend/src`, gồm route, handler, service/repository, EF mapping và migration. Một endpoint được đếm theo cặp HTTP method + path; hai method trên cùng URL tính riêng. Nếu một controller có nhiều route prefix thì mỗi path thực tế được tính riêng. Kết quả không xác nhận trạng thái database hay cấu hình đang chạy ở môi trường triển khai.

## Mục lục module

| Module | Chức năng chính | Số endpoint | Báo cáo |
|---|---|---:|---|
| Admission | Check-in, offline sync, assignments, gates | 14 | [Báo cáo](modules/admission.md) |
| Booking | Hold, order, xác nhận hold nội bộ | 10 | [Báo cáo](modules/booking.md) |
| Catalog | Event, show, ticket type, venue | 23 | [Event](modules/catalog/events.md), [Show và vé](modules/catalog/sales-venues.md) |
| Identity | Tài khoản, đăng nhập, RBAC, tổ chức | 73 | [Tài khoản và đăng nhập](modules/identity/account-session.md), [User và RBAC](modules/identity/users-rbac.md), [Tổ chức](modules/identity/organizations.md) |
| Inventory | Snapshot tồn kho, SSE availability | 2 | [Báo cáo](modules/inventory.md) |
| Map Definition | Live map, snapshot map version | 4 | [Báo cáo](modules/map-definition.md) |
| Media | Upload, download, multipart upload, admin list | 15 | [Báo cáo](modules/media.md) |
| Notification | User notifications, device, preferences, template/config | 28 | [Gửi và truy vấn](modules/notification/user-delivery.md), [Template và cấu hình](modules/notification/admin-config.md) |
| Payment | Tạo attempt, webhook, review/refund | 12 | [Báo cáo](modules/payment.md) |
| Ticketing | Vé của tôi, phát hành QR | 2 | [Báo cáo](modules/ticketing.md) |
| Shared API | Báo cáo organizer, payout/fee, order ops, outbox, health | 45 | [Tài chính](modules/platform/finance.md), [Orders và reports](modules/platform/orders-reports.md), [Operations](modules/platform/operations.md) |

## Cách đọc và phạm vi

Mỗi báo cáo module liệt kê endpoint kèm mục đích, request/response, quyền, lỗi, luồng gọi và bảng dữ liệu có liên quan. Với bảng thuộc module khác, báo cáo chỉ nêu phần module hiện tại sử dụng và dẫn tới báo cáo sở hữu schema để tránh chép lặp. Các mục “Chưa thể xác minh” phân biệt rõ điều code thể hiện với điều cần cấu hình hoặc runtime mới kết luận được. Khi route không khai báo đầy đủ một hợp đồng (ví dụ lỗi do middleware hoặc DTO do service tạo), báo cáo nói rõ giới hạn thay vì suy đoán.

## Cách đọc schema database

Mỗi báo cáo sở hữu schema có bảng riêng cho entity/table: cột và kiểu dữ liệu, nullable/default, PK, FK/quan hệ, unique/check/index; kèm sơ đồ ERD để nhìn trực tiếp bảng nào nối với bảng nào. Phần migration viết theo dạng **trước → sau**, chỉ ra bảng/cột/index/constraint được tạo, thêm, siết hoặc đổi. Bảng thay đổi API ghi rõ INSERT/UPDATE/DELETE, tên cột bị tác động, giá trị lấy từ đâu, điều kiện, transaction/rollback và side effect. Đây là phần diễn giải schema; đường dẫn/dòng nguồn được giữ để truy xuất chứ không thay cho nội dung mô tả.

Báo cáo dùng chung schema không chép lại toàn bộ: chúng ghi bảng/cột được đọc hoặc cập nhật, có sơ đồ luồng phụ thuộc và liên kết tới module sở hữu định nghĩa. Schema là theo source trong repository, không phải bản trích xuất từ DB production; vì vậy tài liệu không khẳng định migration đã được apply trên môi trường đang chạy.

## Cách đếm

Chức năng được đếm theo từng mục đánh số trong phần `Chức năng` của các báo cáo; báo cáo tách module được cộng lại: Admission 4, Booking 3, Catalog 7, Identity 11, Inventory 2, Map Definition 3, Media 4, Notification 7, Payment 4, Ticketing 2, Shared API 9. Endpoint được tính từ route declarations trong controller/minimal API; method được nhân theo route prefix khi một action kế thừa nhiều prefix. Route điều kiện cấu hình được tính khi được khai báo trong source. Templates có 8 action; Order Operations có 9 URL/method sau khi nhân route prefix.

“Chức năng” là nhóm hành vi đánh số trong báo cáo module, không phải số method trong source; “endpoint” là method/path theo quy tắc trên.

## Tổng kết và phần chưa thể xác minh

**Tổng đã rà soát: 11 module, 56 chức năng, 228 endpoint.**

- Không kết nối database trong quá trình audit; schema mô tả là EF model/migration trong repository, không khẳng định migration đã được apply ở môi trường nào.
- Kết quả thật của email, SMS, FCM, object storage, RabbitMQ và cổng thanh toán còn phụ thuộc cấu hình/credentials, provider và worker runtime; báo cáo chỉ mô tả lời gọi/ghi nhận nhìn thấy trong code.
- Một số adapter có nhiều triển khai (in-memory/PostgreSQL) được chọn bằng DI/configuration; khi luồng được cấu hình động, báo cáo chỉ ghi rõ implementation và điều kiện lựa chọn hiện diện trong source, không suy diễn môi trường đang chạy.
- Lỗi ngoại lệ không được handler bắt tại chỗ phụ thuộc middleware/global exception mapping; báo cáo đánh dấu phần đó thay vì gán một HTTP status không được kiểm chứng từ handler.
- Cấu hình lưu trữ scoped của Notification và authorization toàn cục cho template cần kiểm tra ở runtime (`[Template và cấu hình](modules/notification/admin-config.md)`).
- Chính sách giữ/xóa object theo storage provider và một số status/error của internal media phụ thuộc adapter (`[Media](modules/media.md)`).
- Rollback/SQL raw của replace-all map, aggregate/table của từng object duplicator và authorization fallback health chưa thể suy ra chỉ từ controller (`[Map Definition](modules/map-definition.md), [Operations](modules/platform/operations.md)`).
- Một số response projection và lỗi do DTO/service lớn tạo ra cần đọc thêm phần “Chưa rõ” trong báo cáo Catalog và organizer reports; route-level behavior, các trường đã thấy và giới hạn đã ghi rõ tại đó (`[Catalog — Event](modules/catalog/events.md), [Orders và reports](modules/platform/orders-reports.md)`).
