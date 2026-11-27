# Báo cáo UI, API và design các màn người mua vé

Ngày kiểm tra: **27/11/2026**, múi giờ **Asia/Ho_Chi_Minh**. Nguồn giao diện: Docker tại `http://localhost:3000`.

**Cập nhật sau audit:** MFA đã sửa và kiểm tra thật; hold/quote/order, reset mật khẩu và footer đã được xử lý trong [báo cáo sửa luồng người mua](buyer-flow-fixes.md). Sau khi quyền MCP Pencil được mở lại, hai component footer và 31 instance đã được đồng bộ và lưu trong `.pen`. Nội dung, ảnh và các frame audit dạng layer phẳng bên dưới vẫn giữ nguyên như bằng chứng audit ban đầu.

## Kết quả bàn giao

- Chụp giao diện hiện tại trước khi dựng từng màn; lưu cả ảnh viewport và ảnh toàn trang ở **1440 × 1000** và **390 × 844**.
- **82 bản màn hình từ 41 màn/trạng thái**: **60 bản Docker thật** và **22 bản UI hiện có với phản hồi API kiểm soát**. Các bản demo có nhãn riêng trong tên frame và manifest.
- **14 bản đề xuất riêng**: đăng nhập/đăng ký dành cho người mua (4 bản); thiết bị với danh sách, xác nhận đăng xuất, trống, lỗi và chưa khả dụng (10 bản).
- Bổ sung UI Kit biểu mẫu/thông báo và hướng dẫn đọc canvas. Tổng cộng **98 frame** mới thuộc nhóm `Người mua / …` trong [ticketing.pen](D:/ticketing-platform/design/ticketing.pen).
- Design có text, trường nhập liệu, icon, ảnh, khu vực và ghế chỉnh sửa được. Sơ đồ chỗ ngồi được chuyển từ hình học đang render trong Docker sang path/ellipse/text; không dùng ảnh chụp toàn màn làm design.
- Đối chiếu SHA-256 của **1.380 tệp production đã được Git theo dõi** với mốc bắt đầu: **không có tệp nào thay đổi**. Không build lại Docker, sửa mã nguồn, migration hay cấu hình ứng dụng trong công việc này.

## Phát hiện cần xử lý

| Ưu tiên | Chức năng / vấn đề | Tình trạng UI | Tình trạng API / dữ liệu | Kết luận và design |
| --- | --- | --- | --- | --- |
| P1 | Thiết lập xác thực hai lớp | Có UI ba bước, quản lý MFA và ô nhập mã khi đăng nhập | `GET /api/v1/account/mfa/status` trả 200; **`POST /api/v1/account/mfa/setup` trả 500** | Không phải thiếu UI hoặc thiếu endpoint. API đang lỗi truy cập bảng. Đã lưu màn lỗi thật; các bước phía sau chỉ là UI demo có nhãn. |
| P1 | Danh sách thiết bị / phiên đăng nhập | Route `/account/devices` chỉ hiển thị “sẽ sớm khả dụng”; chưa có danh sách và thao tác đăng xuất thiết bị | Không tìm thấy API tự phục vụ để người mua liệt kê phiên hoặc thu hồi từng phiên. `/api/v1/session` chỉ đọc phiên hiện tại; `/auth/logout` đăng xuất phiên hiện tại. API admin thu hồi phiên người dùng không thay thế được API cho người mua | **Thiếu cả UI chức năng và API phù hợp**. Giữ bản Docker hiện tại; bổ sung phương án design đủ danh sách, xác nhận, trống, lỗi và chưa khả dụng. |
| P2 | Đổi ảnh đại diện | Nút “Đổi ảnh” bị disabled, có nội dung “sẽ sớm khả dụng” | Hợp đồng profile hiện chỉ có displayName, email, rowVersion; chưa có trường/luồng gắn avatar vào tài khoản. API media dùng chung không đồng nghĩa đã có tích hợp avatar | **Chưa có UI thao tác và tích hợp API avatar tài khoản**. Design đối chiếu giữ trạng thái disabled, không trình bày như tính năng đã hoạt động. |
| P2 | Đăng nhập/đăng ký cho người mua | Vẫn hiển thị “CỔNG QUẢN TRỊ SỰ KIỆN” và “Đăng nhập để tiếp tục quản lý sự kiện của bạn.”; đăng ký vẫn dùng lời chào trở lại | Đăng ký 202, xác nhận email 200, đăng nhập 200 và phiên người dùng hoạt động | **Lệch nội dung UI theo đối tượng sử dụng**, không phải thiếu API. Có 4 bản đề xuất đổi lời chào sang tài khoản người mua, đặt vé và quản lý vé. |
| P2 | Các trang từ footer | Nhiều mục dùng `href="#"`: điều khoản, bảo mật, hoàn tiền, hướng dẫn, FAQ; các nút kho ứng dụng và mạng xã hội cũng là placeholder | `/terms` có UI tĩnh nhưng footer chưa liên kết tới route này. Không thấy route trang riêng cho bảo mật, hoàn tiền, hướng dẫn và FAQ trong router hiện tại | **Thiếu điều hướng và một số UI/nội dung trang**. Không kết luận thiếu API vì nội dung tĩnh có thể không cần API riêng. Không tự soạn chính sách kinh doanh/pháp lý. |
| P2 | Trở về từ VNPay/PayPal | Có UI fallback khi thiếu đơn; VNPay đưa chi tiết kỹ thuật IPN vào nội dung dành cho khách; khi thiếu order chỉ hướng dẫn mở danh sách đơn, chưa có thao tác trực tiếp rõ ràng | Có API đọc trạng thái đơn và endpoint thanh toán. Lần kiểm tra này không tạo đơn hay thanh toán thật | **Có UI và API trong code, cần cải thiện nội dung/đường quay lại**. Đã dựng fallback thật và trạng thái đơn hủy bằng dữ liệu kiểm soát. Chưa xác nhận cổng thanh toán end-to-end. |
| P2 | Mốc bắt đầu giữ vé trong điều khoản | `/terms` nói 15 phút kể từ khi chọn vé; màn chọn vé nói chỉ giữ vé sau khi xác nhận lựa chọn | Luồng UI gọi tạo hold khi xác nhận lựa chọn; việc bấm tăng số lượng trong lần chụp không tạo hold | **Nội dung hai màn chưa thống nhất**. Cần thống nhất với thời điểm server thực sự tạo hold khi triển khai; chưa sửa câu chữ hoặc thời lượng trong code. |
| P3 | “Đổi mật khẩu lần cuối” | UI đang hiển thị “Chưa có thông tin”, giá trị sau đổi mật khẩu được giữ bằng state trong trang | Chưa thấy trường thời gian đổi mật khẩu trong hợp đồng profile/status đang dùng | **Thiếu dữ liệu được cung cấp cho UI hiện tại**. Chưa xác nhận một API chuyên biệt cho mốc thời gian này; không suy diễn từ ngày tải trang. |

### Bằng chứng lỗi MFA

Phản hồi thực của `POST /api/v1/account/mfa/setup`:

```text
HTTP 500
Npgsql.PostgresException: 42P01: relation "identity.user_tokens" does not exist
```

Truy vấn chỉ đọc `information_schema.tables` trên `ticketing-postgres` xác nhận:

```text
auth | user_claims
auth | user_logins
auth | user_tokens
```

[AuthDbContext.cs](D:/ticketing-platform/production/backend/src/Modules/Ticketing.Identity/Infrastructure/Persistence/Auth/AuthDbContext.cs:77) ánh xạ claim/login/token sang schema `identity`, trong khi snapshot/migration cũ có các bảng ở `auth`. Đây là bằng chứng về **độ lệch giữa mapping và database Docker hiện tại**; không khẳng định chỉ cần chạy một migration bất kỳ là đủ sửa lỗi. Không thực hiện di chuyển bảng hay thay đổi schema trong đợt này.

Ảnh lỗi thật: [desktop](D:/ticketing-platform/design/reference/buyer-audit/mfa-setup-error-1440-viewport.png), [mobile](D:/ticketing-platform/design/reference/buyer-audit/mfa-setup-error-390-viewport.png).

## Đối chiếu từng nhóm UI và API

| Nhóm | UI hiện tại | API liên quan | Mức kiểm chứng |
| --- | --- | --- | --- |
| Danh sách / tìm kiếm / bộ lọc | Có danh sách, danh mục, ngày, tìm kiếm, phân trang/tải thêm, trống và lỗi | `GET /api/catalog/events`, `GET /api/catalog/categories` | API thật trả 200. Chụp bộ lọc và bộ lọc ngày mở. Lỗi tải dùng phản hồi 503 kiểm soát. |
| Chọn vé | Có sơ đồ khu vực/ghế, chú giải, giá vé, số lượng GA, tổng tiền và nút giữ vé | `GET /api/catalog/events/{id}`, `GET /api/catalog/shows/{id}/map`, `GET /api/inventory/shows/{id}/availability`, `POST /api/booking/holds` | Ba API đọc trả 200. Chụp mặc định và chọn 1 vé đứng. Không bấm xác nhận giữ vé; không kiểm thử POST tạo hold trong đợt này. |
| Đăng ký | Có biểu mẫu email, tên, mật khẩu và chấp nhận điều khoản | `POST /api/v1/account/register` | Tạo tài khoản kiểm thử riêng, API trả 202. Không dùng tài khoản người dùng thật. |
| Xác nhận email | Có màn thành công, liên kết không hợp lệ và gửi lại | `POST /api/v1/account/confirm-email`, `POST /api/v1/account/resend-confirmation` | Xác nhận thật trả 200. Gửi lại với email không tồn tại cho phản hồi trung lập; không chứng minh email thực được giao tới hộp thư. |
| Đăng nhập | Có form, kiểm tra trường bắt buộc, chuyển về route cần đăng nhập | `POST /api/v1/account/login`, `/auth/login`, `GET /api/v1/session` | Đăng nhập thật trả 200, hoàn thành chuyển hướng phiên và vào được trang tài khoản. Ô MFA được chụp bằng API demo do setup thật đang lỗi. |
| Quên / đặt lại mật khẩu | Có biểu mẫu, trạng thái đã gửi, liên kết không hợp lệ | `POST /api/v1/account/forgot-password`, `POST /api/v1/account/reset-password` | Quên mật khẩu được gọi với email không tồn tại. Biểu mẫu reset dùng token kiểm tra không gửi; chưa kiểm chứng đổi mật khẩu qua email end-to-end. |
| Hồ sơ | Có đọc/sửa tên, email readonly, ảnh đại diện chưa khả dụng | `GET/PUT /api/v1/account/profile` | GET thật 200. Chưa gửi PUT; không thay đổi hồ sơ trong đợt chụp. Email readonly là hành vi hiện có, không tự kết luận là lỗi. |
| Bảo mật / đổi mật khẩu | Có trang tổng quan và drawer đổi mật khẩu | `POST /api/v1/account/change-password`, `GET /api/v1/account/mfa/status` | Chụp UI và drawer; GET MFA 200. Không đổi mật khẩu tài khoản. Endpoint đổi mật khẩu có trong backend nhưng chưa gọi để xác nhận thành công. |
| Thiết lập / quản lý MFA | Có đủ UI ba bước, mã khôi phục và quản lý | `/api/v1/account/mfa/{status,setup,confirm,disable}`, `/mfa/recovery-codes/regenerate`, `/login/mfa` | Setup thật 500. Confirm/disable/regenerate và đăng nhập MFA chưa được kiểm chứng thật; ảnh demo không thay thế kết quả API. |
| Thiết bị | Chỉ là placeholder; điều hướng gắn “Sắp ra mắt” | Chưa tìm thấy API self-service list/revoke | Cần phát triển UI và API; đã có design đề xuất. Không gán các phiên demo vào dữ liệu thật. |
| Điều khoản | Có trang nội dung tĩnh | Không cần API riêng trong triển khai hiện tại | Chụp nguyên nội dung hiện có; ghi nhận lệch mô tả thời điểm giữ vé. |
| Không tìm thấy / phiên không khả dụng | Có trang 404, sự kiện không tìm thấy, hold không khả dụng | API event/hold trả 404 với ID kiểm tra không tồn tại | 404 là phản hồi đúng cho dữ liệu kiểm tra, không phải bằng chứng thiếu API. |
| Sự kiện kết thúc / hold và đơn hết hạn / đơn hủy | Có nhánh UI xử lý trong code | API đọc event, hold và order đã có; thanh toán có endpoint riêng | Chụp bằng phản hồi trạng thái kiểm soát, không sửa dữ liệu sự kiện/đơn thật để tạo tình huống. |
| Lỗi kiểm tra phiên | Có UI báo lỗi và thử lại | `GET /api/v1/session` | Chụp bằng phản hồi 503 kiểm soát. Chuyển tới đăng nhập khi chưa có phiên được kiểm tra bằng guest thật. |

## Bằng chứng, cấu trúc design và giới hạn

- [Bộ ảnh chính](D:/ticketing-platform/design/reference/buyer-audit/README.md): 64 bản màn/trạng thái, mỗi bản có `*-viewport.png`, `*-full.png` và JSON hình học/nội dung.
- [Manifest bộ ảnh chính](D:/ticketing-platform/design/reference/buyer-audit/capture-manifest.json): nguồn, thời điểm, kích thước, mode thật/demo và nhật ký HTTP.
- [Manifest trạng thái bổ sung](D:/ticketing-platform/design/reference/buyer-state-audit/capture-manifest.json): 18 bản, bao gồm 6 bản Docker thật và 12 bản API kiểm soát.
- [Danh mục frame và kiểm tra bố cục](D:/ticketing-platform/design/reference/buyer-audit/design-inventory.json): 98 frame; không có frame đang placeholder, kích thước rỗng, nội dung con vượt cạnh phải theo kiểm tra hình học, hoặc frame mới chồng nhau.
- [Đối chiếu mã nguồn](D:/ticketing-platform/design/reference/buyer-audit/source-verification.json): 1.380 tệp production được kiểm tra, không có thay đổi so với mốc bắt đầu.
- Các màn có chữ **Docker** tái hiện UI đã chụp; **UI demo · API setup lỗi** là UI MFA bị chặn; **UI demo · Trạng thái kiểm soát** là tình huống được chủ động cung cấp dữ liệu; **Đề xuất** là phương án thiết kế chưa triển khai.
- Trong design, số ghế lấy từ canvas dùng font Inter thay Arial vì font renderer không hỗ trợ Arial; mã đơn dùng Roboto Mono thay ui-monospace. Hình học khu vực/ghế và nội dung được giữ theo ảnh chụp.
- QR, khóa thiết lập và mã khôi phục MFA demo được che; không lưu mật khẩu, token xác nhận, cookie đăng nhập hoặc khóa MFA thật vào bộ tài liệu.
- Các lần chụp có tạo tài khoản thử riêng trong Docker với miền `example.test`. Không tạo hold, đơn hàng, thanh toán hoặc bật MFA thật. Không thay đổi backend/database để làm các tình huống lỗi biến mất.
- Không chạy lại unit test hoặc build ứng dụng vì không sửa mã nguồn; kiểm tra bằng trình duyệt, HTTP thực/kiểm soát, hình học design và băm tệp.

## Thứ tự triển khai đề nghị sau khi duyệt design

1. Xử lý độ lệch schema Identity đang chặn MFA; sau đó kiểm tra lại setup, confirm, recovery, disable và login MFA bằng API thật.
2. Thống nhất hợp đồng API quản lý phiên cho người mua, rồi triển khai UI thiết bị theo phương án design; giữ placeholder thân thiện trong thời gian chưa có API.
3. Chỉnh lời chào đăng nhập/đăng ký theo đối tượng người mua; sửa liên kết footer tới `/terms` và xác định nội dung các trang còn thiếu.
4. Xác định hợp đồng avatar và thời điểm đổi mật khẩu gần nhất nếu đưa hai chức năng này vào phạm vi sản phẩm.
5. Kiểm thử reset mật khẩu/email và cổng thanh toán end-to-end trong môi trường kiểm thử phù hợp; thống nhất nội dung điều khoản với thời điểm tạo hold.

## Danh mục màn và trạng thái trong file design

| Màn / trạng thái | Bằng chứng | Frame desktop | Frame mobile | Ảnh Docker / UI hiện có |
| --- | --- | --- | --- | --- |
| Tìm kiếm sự kiện | Docker thật | `BssfD` | `pKjbT` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/catalog-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/catalog-390-viewport.png) |
| Tìm kiếm / Không có kết quả | Docker thật | `L9JCw` | `qyJIZ` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/catalog-empty-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/catalog-empty-390-viewport.png) |
| Đăng nhập | Docker thật | `Y5E6E0` | `byaR6` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/login-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/login-390-viewport.png) |
| Đăng ký | Docker thật | `Pc2ni` | `T4chs` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/register-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/register-390-viewport.png) |
| Quên mật khẩu | Docker thật | `ZWOyD` | `EO8MW` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/forgot-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/forgot-390-viewport.png) |
| Đặt lại mật khẩu / Liên kết không hợp lệ | Docker thật | `AWxKq` | `MjaDR` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/reset-invalid-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/reset-invalid-390-viewport.png) |
| Đặt lại mật khẩu / Biểu mẫu | Docker thật | `M2y62` | `e4h95p` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/reset-form-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/reset-form-390-viewport.png) |
| Xác nhận email / Liên kết không hợp lệ | Docker thật | `o5Kb5Z` | `gHOBZ` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/confirm-invalid-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/confirm-invalid-390-viewport.png) |
| Gửi lại email xác nhận | Docker thật | `DRc8S` | `QvBUS` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/resend-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/resend-390-viewport.png) |
| Điều khoản mua vé | Docker thật | `euBrB` | `Ei1pj` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/terms-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/terms-390-viewport.png) |
| Không tìm thấy trang | Docker thật | `D4QYdN` | `WkhHT` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/not-found-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/not-found-390-viewport.png) |
| Không tìm thấy sự kiện | Docker thật | `zIX34` | `e6Fcp` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/event-not-found-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/event-not-found-390-viewport.png) |
| Đăng nhập / Lỗi nhập liệu | Docker thật | `O5Dl1K` | `dGDH8` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/login-validation-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/login-validation-390-viewport.png) |
| Quên mật khẩu / Đã gửi hướng dẫn | Docker thật | `VlKxk` | `FyLXq` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/forgot-sent-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/forgot-sent-390-viewport.png) |
| Xác nhận email / Đã gửi lại | Docker thật | `F20Nf` | `kGhvh` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/resend-sent-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/resend-sent-390-viewport.png) |
| Xác nhận email / Thành công | Docker thật | `ZZxnM` | `CvxMK` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/confirm-success-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/confirm-success-390-viewport.png) |
| Hồ sơ cá nhân | Docker thật | `yLVvP` | `a02Kkl` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/profile-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/profile-390-viewport.png) |
| Bảo mật tài khoản | Docker thật | `P3Aot` | `WKB1p` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/security-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/security-390-viewport.png) |
| Thiết bị đăng nhập | Docker thật | `ZoPSi` | `wlcOf` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/devices-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/devices-390-viewport.png) |
| Chọn vé / Sơ đồ chỗ ngồi | Docker thật | `MmnwE` | `VtiK8` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/booking-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/booking-390-viewport.png) |
| Kết quả quay về VNPay / Thiếu đơn hàng | Docker thật | `EcWsb` | `Q5xaO` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/payment-return-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/payment-return-390-viewport.png) |
| PayPal / Hủy thanh toán | Docker thật | `YfjYX` | `g5rUz` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/paypal-cancel-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/paypal-cancel-390-viewport.png) |
| Checkout / Phiên không khả dụng | Docker thật | `D8YhA` | `ou133` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/checkout-unavailable-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/checkout-unavailable-390-viewport.png) |
| Thiết lập xác thực hai lớp / Bắt đầu | Docker thật | `S3tte` | `x22Cgs` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/mfa-step1-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/mfa-step1-390-viewport.png) |
| Chọn vé / Đã chọn vé đứng | Docker thật | `q3gd8k` | `fcNvG` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/booking-selected-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/booking-selected-390-viewport.png) |
| Đổi mật khẩu | Docker thật | `HObvI` | `wXWB5` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/change-password-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/change-password-390-viewport.png) |
| Thiết lập xác thực hai lớp / API lỗi | Docker thật | `gjm10` | `H2thaO` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/mfa-setup-error-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/mfa-setup-error-390-viewport.png) |
| Thiết lập xác thực hai lớp / Quét QR | UI MFA · API demo | `ZvGOa` | `MHD7o` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/mfa-step2-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/mfa-step2-390-viewport.png) |
| Thiết lập xác thực hai lớp / Mã khôi phục | UI MFA · API demo | `qyDW6` | `SebWi` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/mfa-step3-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/mfa-step3-390-viewport.png) |
| Bảo mật / Đã bật xác thực hai lớp | UI MFA · API demo | `Ho6L7` | `Bj9L1` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/security-enabled-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/security-enabled-390-viewport.png) |
| Quản lý xác thực hai lớp | UI MFA · API demo | `ZxaSo` | `EmzTH` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/mfa-manage-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/mfa-manage-390-viewport.png) |
| Đăng nhập / Xác thực hai bước | UI MFA · API demo | `CT895` | `B9djl0` | [Desktop](D:/ticketing-platform/design/reference/buyer-audit/login-mfa-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-audit/login-mfa-390-viewport.png) |
| Tìm kiếm / Bộ lọc mở | Docker thật | `f9y4Fh` | `lGBQ4` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/catalog-filter-open-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/catalog-filter-open-390-viewport.png) |
| Tìm kiếm / Lọc theo ngày mở | Docker thật | `vbkwx` | `Q4U5g` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/catalog-date-open-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/catalog-date-open-390-viewport.png) |
| Tài khoản / Yêu cầu đăng nhập | Docker thật | `VDlZ8` | `TeTen` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/session-required-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/session-required-390-viewport.png) |
| Tìm kiếm / Lỗi tải sự kiện | UI · Trạng thái kiểm soát | `Sa9e8` | `VJqij` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/catalog-error-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/catalog-error-390-viewport.png) |
| Sự kiện / Đã kết thúc | UI · Trạng thái kiểm soát | `euKeb` | `rXYeT` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/event-ended-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/event-ended-390-viewport.png) |
| Checkout / Đơn hết hạn | UI · Trạng thái kiểm soát | `m1L10` | `g1oYNZ` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/order-expired-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/order-expired-390-viewport.png) |
| Checkout / Hết hạn giữ vé | UI · Trạng thái kiểm soát | `l7lLLq` | `m2wUK` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/hold-expired-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/hold-expired-390-viewport.png) |
| VNPay / Đơn đã hủy | UI · Trạng thái kiểm soát | `z8VbFV` | `odahD` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/order-cancelled-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/order-cancelled-390-viewport.png) |
| Tài khoản / Lỗi kiểm tra phiên | UI · Trạng thái kiểm soát | `Yvgfy` | `qaEZW` | [Desktop](D:/ticketing-platform/design/reference/buyer-state-audit/session-error-1440-viewport.png) · [Mobile](D:/ticketing-platform/design/reference/buyer-state-audit/session-error-390-viewport.png) |

### Các phương án đề xuất riêng

| Phương án | Frame desktop | Frame mobile |
| --- | --- | --- |
| Đăng nhập / Đề xuất lời chào | `EfzU7` | `jfKIZ` |
| Đăng ký / Đề xuất lời chào | `Sk1jT` | `d06jOY` |
| Thiết bị / Danh sách / Đề xuất · Chưa có API | `p3wYs3` | `qeP0L` |
| Thiết bị / Xác nhận đăng xuất / Đề xuất · Chưa có API | `QkHlV` | `CxzMM` |
| Thiết bị / Trống / Đề xuất · Chưa có API | `ttJ99` | `dGf0g` |
| Thiết bị / Lỗi tải / Đề xuất · Chưa có API | `aofMF` | `t4BfGB` |
| Thiết bị / Chưa khả dụng / Đề xuất · Chưa có API | `k9Zs7` | `JrrJm` |
