# Sơ đồ class — toàn bộ phạm vi chức năng trong source

Mở **[class-00-tong-quan-nghiep-vu.drawio](class-00-tong-quan-nghiep-vu.drawio)** trước để xem các lớp nghiệp vụ chính. Sau đó mở file module và chọn tab/page ở cạnh dưới draw.io. Mỗi file chi tiết có nhiều page; cùng một class chỉ có một ô đầy đủ, các ô nét đứt là tham chiếu. Tìm tên lớp trong [TYPE-INDEX.csv](TYPE-INDEX.csv) để biết file và page chính xác.

## Phạm vi và mức đầy đủ

- Backend: **535 file C#**, **1081 khai báo**, gộp partial thành **1080 kiểu**, **6961 member**. Bao gồm class, record, struct, interface, enum; cả public/private/protected/internal, constructor thường và primary constructor, thuộc tính, field, phương thức, event và operator.
- Frontend: **226 file TS/TSX**, **638 kiểu/module**, **2607 member/operation**. Bao gồm các class, interface, type alias, enum thực; function component/helper/API object được thể hiện bằng `«React/TS module»`, không giả thành class. Kiểu trả về không ghi rõ trong source được đánh `inferred`, không tự đoán.
- Android: **3 lớp**, gồm MainActivity và hai anonymous client trong một file Java, **25 member**; signature đối chiếu source trực tiếp. Callback/lambda nội bộ không biến thành lớp mới.
- Loại trừ file migration, EF model snapshot, `bin/obj`, test, declaration `.d.ts`, `api.generated.ts` và code thử nghiệm ngoài production. Các file không có khai báo kiểu/module như CSS, asset, cấu hình và host top-level chỉ cấu hình DI không tạo class giả. Có manifest source trong [COVERAGE.md](COVERAGE.md).
- Đây là class diagram của **cấu trúc implementation hiện có**, bao gồm cả lớp hỗ trợ/development/legacy nếu còn trong production. Có lớp trong code không chứng nhận chức năng được bật hoặc môi trường triển khai đã chạy thành công.

Xem thêm [Chức năng → lớp và trang](FUNCTION-MAP.md) để đi từ use case tới class cụ thể.

## Các module và chức năng

| File class diagram | Phạm vi chức năng | Kiểu/module | Page |
|---|---|---:|---:|
| [Identity](class-01-identity.drawio) | Tài khoản, đăng nhập, MFA, phiên BFF/OpenIddict, tổ chức, thành viên, RBAC, permission, audit | 208 | 54 |
| [Catalog](class-02-catalog.drawio) | Tìm kiếm, địa điểm, sự kiện, danh mục, suất diễn, hạng vé, duyệt/hủy sự kiện, lịch vòng đời | 95 | 29 |
| [MapDefinition](class-03-mapdefinition.drawio) | Biên tập sơ đồ, khu vực, hàng, ghế, ảnh nền, revision và snapshot phiên bản | 23 | 7 |
| [Inventory](class-04-inventory.drawio) | Tồn kho ghế/GA, giữ chỗ, trả chỗ, bán vé, snapshot, expiry và realtime SignalR | 40 | 11 |
| [Booking](class-05-booking.drawio) | Hold, đơn hàng, người mua, giá/phí, đồng ý điều khoản, idempotency, truy vấn và hết hạn | 114 | 28 |
| [Payment](class-06-payment.drawio) | VNPAY/PayPal, attempts, capture, webhook/IPN, settlement, refund, ngoại lệ và reconciliation | 53 | 17 |
| [Ticketing](class-07-ticketing.drawio) | Phát hành vé qua RabbitMQ, inbox, ví vé, ký/đọc QR, thu hồi và đối soát phát hành | 59 | 15 |
| [Admission](class-08-admission.drawio) | Cổng, phân công, kiểm tra QR, check-in online/offline, đồng bộ, audit và giới hạn tần suất | 74 | 18 |
| [Media](class-09-media.drawio) | Upload/chunk, ảnh/video, variant, storage local/MinIO, transcode, media references và cleanup | 67 | 20 |
| [Notification](class-10-notification.drawio) | Template/version, email Brevo, thông báo, tùy chọn, thiết bị, lịch gửi, retry và delivery log | 130 | 34 |
| [Api](class-11-api.drawio) | Host/composition, API vận hành đơn, báo cáo BTC, phí, payout, health, outbox và reconciliation nền | 58 | 16 |
| [Core](class-12-core.drawio) | Contracts liên module, DTO dùng chung, abstraction, mã lỗi, tiền và quy tắc nghiệp vụ chung | 87 | 19 |
| [Infrastructure](class-13-infrastructure.drawio) | PostgreSQL/UoW, outbox/inbox, RabbitMQ, Redis/cache, middleware, auth và rate limiting | 72 | 19 |
| TicketIssuance.Worker | Host riêng cho worker phát hành vé (các worker implementation ở module Ticketing); host top-level không khai báo class riêng | 0 | 0 |
| [Frontend](class-15-frontend.drawio) | Class/interface/type alias và module React/TypeScript thực: toàn bộ các khu vực giao diện | 638 | 223 |
| [Android](class-16-android.drawio) | WebView scanner: cấu hình origin, camera permission, điều hướng và vòng đời Activity | 3 | 1 |

## Quan hệ UML và căn cứ

- `«extends»`: kế thừa được khai báo trong base list, đường liền, tam giác rỗng.
- `«implements»`: thực thi interface nội bộ xác định được, đường đứt, tam giác rỗng.
- `«association»`: property/field có kiểu trỏ tới một kiểu khác trong source, đường liền. DbSet/collection cũng thuộc nhóm này; đây không tự đồng nghĩa composition hay khóa ngoại database.
- `«FK»`: khóa ngoại đã đối chiếu `HasOne/HasForeignKey` trong DbContext. Các lớp mirror như `OrderItemLink`/`TicketPrincipal` vẫn là lớp riêng trong sơ đồ, không bị đồng nhất với entity module khác chỉ vì dùng chung bảng.
- `«uses»`: dependency qua constructor/parameter/return type hoặc import frontend tường minh. Những API endpoint dạng method được giữ trong lớp Endpoints/Controller tương ứng.
- Một cặp lớp gộp nhiều quan hệ cùng hướng thành quan hệ mạnh nhất: base → FK → association → uses. Hover edge hoặc xem [RELATIONS.csv](RELATIONS.csv) để thấy toàn bộ member/type signature và source tạo cạnh.
- Không tự đoán aggregation/composition, multiplicity hay FK chỉ từ tên `...Id`. Các quan hệ scalar Guid thuần được giữ dưới dạng thuộc tính. Không vẽ liên kết chỉ vì hai lớp có tên tương tự.
- Kiểu framework như `DbContext`, `Activity`, `Task`, `ILogger`, `WebView`, thư viện ngoài và kiểu primitive vẫn có tên trong signature; không nhân bản hàng nghìn lớp framework làm node. Quan hệ chỉ nối tới kiểu nội bộ phân giải được. Các tên còn mơ hồ được ghi ở COVERAGE, không tự chọn đích.
- Chỉ mục và signature được trích từ syntax tree hiện tại, không dùng reflection hoặc nạp test assembly. C# dùng Roslyn có sẵn trong .NET SDK; frontend dùng TypeScript đã cài trong project. Việc đọc syntax không build hoặc sửa ứng dụng.
- Tên tiếng Anh, generic, nullable, async return type giữ theo source. Ô rất dài thể hiện đủ member; không cắt bằng `...`. Source chỉ ghi thuộc tính/signature được khai báo trực tiếp, không mở rộng member kế thừa hay sinh tự động bởi compiler. Record positional parameters được biểu diễn thành property theo cú pháp record.

## Đọc và xuất hình

Mở `.drawio` trong diagrams.net → **File → Open From → Device**. Mỗi tab là một trang ngang, có tên lớp đầu tiên và nhóm Domain/API/Application/Contracts/Infrastructure hoặc khu vực frontend. Dùng Find (Ctrl+F) hoặc TYPE-INDEX để tìm; `«tham chiếu»` ghi rõ module và số trang của lớp đầy đủ. Tab ghi số trang theo thứ tự trong file, không phải số trang sách.

Trang tổng quan chỉ ghi tên lớp để dễ định hướng; mọi member đầy đủ ở trang module. Bộ này ưu tiên tra cứu trên màn hình, không nhồi tất cả lớp lên một ảnh A4. Chọn page cần xuất rồi File → Export as → PNG, Zoom 200%, nền trắng.

**Chưa có PNG/kiểm tra render bằng mắt:** draw.io CLI vẫn không có trên máy. Đã kiểm tra XML không nén, id, tham chiếu cạnh, page ngang, tọa độ ô và đối chiếu độ bao phủ; kết quả chi tiết trong COVERAGE. Không khẳng định đã kiểm tra bố cục bằng ảnh.
