# Use case diagram — toàn bộ chức năng hiện có

**Mở file chính: [uc-full-he-thong.drawio](uc-full-he-thong.drawio).** Đây là bản thay thế phạm vi cho 5 sơ đồ tổng quát ban đầu. Các file cũ vẫn được giữ để tham khảo, không dùng chúng để kết luận độ đầy đủ của bản này.

Bộ mới có **284 use case chi tiết**, **28 nhóm chức năng**, **42 tab/page**, bao phủ **231/231 route riêng biệt** đã trích từ backend hiện tại và thêm các chức năng UI/worker có căn cứ. Trang đầu tổng quan dẫn tới từng nhóm bằng liên kết trên ellipse; chọn tab ở cạnh dưới draw.io để đọc chi tiết. Không cần mở hàng chục file riêng.

## Mục lục nhóm chức năng

| Tab / nhóm | Chức năng | Use case |
|---|---|---:|
| 01 | Đăng ký, đăng nhập và khôi phục tài khoản | 8 |
| 02 | Quản lý hồ sơ, MFA và phiên đăng nhập | 14 |
| 03 | Quản trị tài khoản người dùng | 11 |
| 04 | Quản trị vai trò và quyền | 15 |
| 05 | Quản lý tổ chức | 7 |
| 06 | Quản lý thành viên và quyền tổ chức | 15 |
| 07 | Khám phá sự kiện và chọn vé | 10 |
| 08 | Quản lý và duyệt sự kiện | 11 |
| 09 | Quản lý địa điểm và sơ đồ ghế | 7 |
| 10 | Quản lý suất diễn và hạng vé | 6 |
| 11 | Giữ chỗ và đặt đơn mua vé | 10 |
| 12 | Thanh toán và xác nhận từ cổng | 6 |
| 13 | Xem và phát hành vé QR | 2 |
| 14 | Vận hành cổng và phân công soát vé | 9 |
| 15 | Soát vé trực tuyến, ngoại tuyến và Android | 11 |
| 16 | Vận hành đơn hàng và phát hành thủ công | 5 |
| 17 | Theo dõi bán vé, báo cáo và người tham dự | 9 |
| 18 | Đối soát thanh toán, ngoại lệ và hoàn tiền | 5 |
| 19 | Quản lý chính sách phí | 7 |
| 20 | Đối soát và ghi nhận chi trả | 9 |
| 21 | Quản lý, tải lên và sử dụng media | 15 |
| 22 | Quản lý thông báo cá nhân và thiết bị | 11 |
| 23 | Quản lý template và phiên bản thông báo | 8 |
| 24 | Cấu hình, tạo và lên lịch thông báo | 9 |
| 25 | Giám sát, audit và vận hành hàng chờ | 12 |
| 26 | Xử lý tự động theo thời gian và sự kiện | 25 |
| 27 | Tích hợp máy và chức năng hỗ trợ / thử nghiệm | 11 |
| 28 | Tự động thông báo và xử lý media | 16 |

## Đọc sơ đồ và kiểm tra độ đầy đủ

- [TRACEABILITY.md](TRACEABILITY.md): từng use case → endpoint/UI/handler + dòng source, actor và điều kiện.
- [ENDPOINT-COVERAGE.csv](ENDPOINT-COVERAGE.csv): toàn bộ route → mã use case và tab; giữ riêng API host và worker host dù cùng path health. Một route không bị bỏ qua chỉ vì không có trang UI.
- [WORKER-COVERAGE.csv](WORKER-COVERAGE.csv): từng BackgroundService / outbox consumer → use case hỗ trợ, hoặc lý do legacy.
- [COVERAGE.md](COVERAGE.md): phương pháp kiểm kê, giới hạn, các trang placeholder và điều kiện provider/development.

Mở bằng diagrams.net / draw.io Desktop → File → Open From → Device. XML `<mxfile>` không nén, các actor/ellipse/connector chỉnh sửa được. Mỗi tab nằm trên một trang ngang. Use case có mã, actor nằm ngoài ranh giới hệ thống; hover ellipse để xem căn cứ và điều kiện. `«include»` chỉ dùng cho bước kiểm tra bắt buộc trong code; `«extend»` cho MFA khi tài khoản yêu cầu.

Giữ 5 nhóm actor nghiệp vụ gốc: Khách, Người mua vé, Ban tổ chức, Nhân viên soát vé, Quản trị viên. Actor “Người dùng đăng nhập” dùng chung cho hồ sơ, MFA, thông báo cá nhân; không tạo thêm role ở backend. Actor hỗ trợ gồm VNPAY, PayPal, Brevo, FCM, MinIO, machine client và hệ thống giám sát. “Thời gian/khởi động” là ký hiệu trigger cho worker thực có trong code; không khẳng định project có cron hay scheduler ngoài.

Quan hệ actor là sự tham gia, có thể là người nhận kết quả; không ngụ ý actor khởi tạo mọi xử lý bất đồng bộ. Các use case nhóm 26/28 là mục tiêu hỗ trợ/automation, không thêm module nội bộ làm actor ngoài. Actor BTC/admin có quyền thực tế theo permission + scope của từng endpoint; sơ đồ không thay thế ma trận phân quyền.

**PNG export v1:** Đã xuất và kiểm tra ảnh bằng draw.io CLI 32.6.1: [UC00](uc-00-tong-quan-v1.png), [UC01](uc-01-mua-ve-v1.png), [UC02](uc-02-quan-ly-su-kien-v1.png), [UC03](uc-03-soat-ve-v1.png), [UC04](uc-04-quan-tri-tai-chinh-v1.png), [tổng quan toàn hệ thống](uc-full-he-thong-v1.png). Ảnh `uc-full-he-thong-v1.png` là trang tổng quan đầu tiên; các tab chi tiết còn trong file `.drawio`.
