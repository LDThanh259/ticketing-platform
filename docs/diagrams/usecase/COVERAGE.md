# Kiểm kê phạm vi và kết quả kiểm tra

Snapshot working tree 27/10/2026. Chỉ thêm/sửa tài liệu. Không sửa source và không thực hiện giao dịch/provider thật.

## Phạm vi đã đối chiếu

- Roslyn parse **535 file C# production** không gồm migrations, snapshot, bin/obj; **0 lỗi cú pháp**, **0 biểu thức route chưa phân giải** trong các Map*/Http* đã kiểm kê.
- Trích được 232 khai báo route; một action absolute-route bị lặp do hai prefix controller. Sau loại trùng cùng host/file, verb, path và handler còn **231 route riêng biệt**, được gắn đủ use case.
- Có **284 use case chi tiết**, 28 nhóm, 42 page. Không tính 28 ellipse tổng quan là tính năng bổ sung. Mọi use case chi tiết có path/dòng source và actor.
- 41 class kế thừa BackgroundService hoặc thực thi IOutboxMessageConsumer đã được phân loại. **PaymentConfirmedConsumer** là đường legacy, không phải consumer phát hành vé được đăng ký hiện tại; đường hiện tại là PaymentConfirmedOutboxPublisher → RabbitMQ → PaymentConfirmedRabbitMqWorker.
- Route HTTP không phải thước đo duy nhất: thêm chọn suất/ghế/GA, điều khoản, chọn organization, locale, scanner offline và Android theo source UI. Không tạo use case từ mọi field/method phụ trợ của class diagram.
- Protocol OpenIddict `/connect/token` và `/connect/revocation` được cấu hình trong IdentityModuleExtensions, không phải action MapPost/HttpPost. Chúng là bước giao thức hỗ trợ BFF/machine-client, có căn cứ tại AllowClientCredentialsFlow và SetTokenEndpointUris/SetRevocationEndpointUris; không tính nhầm là route bị thiếu trong bảng action.

## Những điểm đã sửa so với bộ ban đầu

Đã bổ sung quản trị account đầy đủ (lock/unlock/ban/unban/disable/enable/revoke), vai trò/quyền và gán trực tiếp, vòng đời organization/owner, membership và quyền organization; CRUD địa điểm, bản đồ/snapshot, clone event; toàn bộ báo cáo/analytics; chính sách phí và payout theo sự kiện lẫn đơn; media direct/presigned/chunk; thông báo cá nhân, thiết bị, template/version, scope config, manual/scheduled notification; audit, health, outbox replay/dismiss; luồng tự động và chức năng internal/development có điều kiện. Không chỉ đổi tên 48 use case cũ hoặc thay bằng danh sách class.

## Giới hạn và điểm không được diễn giải thành chức năng đã hoàn tất

1. Có code/route không xác nhận deployment đã bật route hoặc provider thật hoạt động. VNPAY phụ thuộc Payment:Vnpay:Enabled; PayPal/currency/refund phải khớp provider hiện tại; FCM và Brevo cần credential hợp lệ. Không thêm MoMo/ZaloPay/cổng khác khi không có code.
2. `SmsService` hiện mô phỏng qua Telegram hoặc log; nhóm 27 ghi đúng là mô phỏng, không khẳng định gửi SMS nhà mạng. Keycloak import là đường migration legacy, không đổi kiến trúc đăng nhập hiện tại khỏi OpenIddict.
3. Notification Create/Schedule dùng userId người gọi trong service; do đó vẽ gửi/lên lịch cho chính mình, không gọi là hệ thống marketing gửi tùy ý cho mọi người. Template hệ thống admin khác EventSpecific/EventDefault config có kiểm tra scope.
4. Payout confirm chỉ ghi nhận khoản tiền chuyển bên ngoài; không có actor ngân hàng chuyển tiền tự động. Refund không tự mở lại tồn kho và không đảm bảo VNPAY có API refund giống PayPal.
5. `/internal/holds/.../confirm` là luồng legacy có policy Admin; không biến thành bước checkout mặc định. Simulate PayPal webhook có guard non-production/flag/IP; demo outbox chỉ Development + flag + demo.*. Trang benchmark `/map`, payment test và theme/template admin được đánh nhóm hỗ trợ, không coi là tính năng bán vé thực.
6. AccountDevicesPage hiện chỉ hiển thị placeholder “sắp có”, không có luồng self-service liệt kê/revoke từng session. Chỉ vẽ xem/refresh/logout phiên và admin revoke-all đúng code; không bịa quản lý thiết bị đăng nhập. DeviceTokens là thiết bị nhận push, một khái niệm khác.
7. EventComingSoonPage (đặc biệt promotions) và trang admin template như marketplace/data-tables/rtl không chứng minh có mã giảm giá, nguồn giới thiệu, marketplace giao dịch thật. Các chức năng finance/team đã có implementation riêng vẫn được vẽ theo endpoint thật; không dùng comment placeholder cũ để phủ nhận code hiện tại.
8. Không có đủ căn cứ cho chuyển nhượng vé, Apple/Google Wallet, tải vé PDF, KYC đầy đủ hay chiến dịch giảm giá; không đưa chúng vào sơ đồ hiện trạng. Nếu “tất cả chức năng” muốn bao gồm cả roadmap chưa triển khai thì đó phải là sơ đồ phạm vi mục tiêu riêng.
9. Use case hỗ trợ kỹ thuật/automation được đánh loại và có source; cleanup/token/outbox không được diễn giải thành hành động trực tiếp của khách mua vé. Quan hệ include/extend mô tả nhánh nghiệp vụ bình thường; replay và nhánh lỗi chi tiết vẫn thuộc sequence.

## Kiểm tra file

- XML không nén parse thành công, id duy nhất từng page, tất cả source/target/parent hợp lệ.
- 42 page đều ngang; mọi shape nằm trong page/container; các ellipse use case chi tiết không chồng nhau.
- 284/284 mã use case xuất hiện đúng một lần ở page chi tiết, có evidence; 231/231 endpoint có mapping; toàn bộ worker/consumer đã phân loại.
- Kiểm tra độc lập xác nhận 4 quan hệ include/extend có hai đầu hợp lệ; đoạn waypoint tường minh không đi xuyên ellipse không liên quan. Không coi kết quả này là xác nhận routing sau render.
- Đã export và kiểm tra ảnh PNG v1 bằng draw.io CLI 32.6.1 cho UC00–UC04 và trang tổng quan đầu tiên của `uc-full-he-thong`; 41 tab chi tiết còn lại nằm trong file `.drawio`.
- Không chạy backend/frontend tests vì không sửa mã ứng dụng. Số lượng và độ bao phủ là kiểm tra tĩnh, không chứng nhận runtime.
