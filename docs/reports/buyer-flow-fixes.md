# Sửa luồng người mua · 27/11/2026

## 1. MFA và schema Identity

- Bảng chuẩn là `identity.user_tokens`, `identity.user_claims`, `identity.user_logins`.
- Nguyên nhân HTTP 500: migration Auth ban đầu tạo ba bảng dưới `auth`; migration chuyển schema trước đây chỉ xử lý `public`. Runtime đã dùng `identity` nên không tìm thấy bảng. FK của bảng cũ còn trỏ `auth.users`.
- Forward migration `RepairIdentityUserStores` chạy sau lịch sử Auth, chuyển bảng và sequence, sửa FK sang `identity.users`. Nếu hai bảng tương ứng cùng có dữ liệu, migration dừng và rollback để operator giải quyết; không ghi đè khóa MFA. Không chuyển runtime về schema cũ.
- Bốn kiểm thử PostgreSQL thật đều pass, không skip: fresh bootstrap, legacy preservation, canonical preservation, conflict rollback. Kiểm tra thêm ghi recovery token/claim và cascade khi xóa user trên DB kiểm thử riêng.
- Docker local: MFA setup/confirm/status, login challenge/TOTP, login bằng recovery code, regenerate và disable đều thành công. Kiểm tra token tồn tại trong `identity.user_tokens`. Bằng chứng chỉ lưu route/status: `design/reference/buyer-fixes/mfa-real.json`; không lưu secret hoặc recovery code.
- Docker ban đầu có `Identity__Mfa__Enabled=false`. Kiểm thử login challenge dùng override local bật cờ này; môi trường triển khai cần bật MFA theo cấu hình vận hành.

`auth.openiddict_*` là các bảng OpenIddict riêng đang được code quản lý. Bản sửa này xử lý các user stores của ASP.NET Identity, không di chuyển OpenIddict hoặc xóa các bảng legacy khác ngoài phạm vi lỗi MFA.

## 2. Hold, báo giá, đơn hàng và khôi phục mật khẩu

- DB Docker trước sửa chỉ có `legacy-zero` v0, trạng thái `Retired`, currencies `[]`. Không có policy Active hỗ trợ VND. Tạo hold không cần policy; GET quote và tạo order mới cần policy. Đây là nguyên nhân thông báo thiếu chính sách phí sau giữ vé, không phải lỗi tìm hold.
- DbSeeder có lệnh riêng `--demo-fee-policy`, chỉ chạy với `ticketing_dev` qua loopback:5433 hoặc Docker local:5432. Lệnh tạo policy VND phí 0, không VAT, ghi rõ LOCAL DEMO ONLY; không seed lại event/inventory, không đổi policy Active hiện có. Nếu policy Active hết hiệu lực/không hỗ trợ VND, dừng để operator xử lý qua quản trị phí. `--check` không ghi dữ liệu. Không thêm chính sách phí mặc định vào API hoặc production migration.
- Đã cấu hình policy demo v1 trong Docker local. Chạy lại `--demo-fee-policy --check` thành công và giữ nguyên policy. Trong môi trường thật, cần cấu hình/publish mức phí được phê duyệt qua quản trị phí.
- Smoke API thật: availability 200 → hold 201 → quote 200 với policy v1 → order 201 → PayPal trả 409 `currency_not_supported` cho VND → cancel order 200. Không ghi nhận thanh toán thành công giả. Các đơn thử đã hủy hoặc hết hạn.
- Reset mật khẩu thật dùng notification outbox local: forgot 202, reset 200, đăng nhập mật khẩu mới 200, mật khẩu cũ 401, dùng lại reset token 400. Không lưu password/token trong bằng chứng.
- Kiểm thử: 48 test fee-policy/admin/registration/payment settlement PostgreSQL đã pass; 12 test calculator pass; 6 Identity API smoke pass khi chạy ngoài sandbox. Lần chạy sandbox ban đầu thất bại vì Windows certificate store/Data Protection bị từ chối, chạy lại đã pass.
- Chưa xác minh giao dịch online thành công end-to-end: sự kiện demo dùng VND không được PayPal hỗ trợ; VNPay đang tắt trong cấu hình local. Không bật provider hoặc thay đổi currency để giả lập giao dịch thật. Các kiểm thử settlement PostgreSQL kiểm tra logic backend, không chứng minh cổng thanh toán nhận tiền.

Bằng chứng route/status: `design/reference/buyer-fixes/api-full.json`.

## 3. Tinh gọn UI người mua

- Chụp Docker trước khi sửa ở 1440px và 390px; ảnh trong `design/reference/buyer-fixes/before/`.
- Footer còn thương hiệu, liên kết sự kiện/ví vé/điều khoản, điện thoại, email và dòng doanh nghiệp. Bỏ link `#`, social/app store giả, các cột dài và nút đổi ngôn ngữ không hoạt động. Tiếp tục mặc định tiếng Việt.
- Chiều cao footer: desktop 662,5 → 178px; mobile 1.255 → 278px. Không tràn ngang tại hai kích thước chụp.
- Đăng nhập/đăng ký dùng nội dung dành cho người mua; đăng ký có tiêu đề riêng. Điều khoản mô tả đúng lúc bắt đầu giữ vé và dùng deadline đang hiển thị, không hứa cứng 15 phút.
- Trang VNPay return dùng màu tối chung, thông báo dễ hiểu, có liên kết ví vé. Trạng thái vẫn đọc từ API; query URL không được dùng để đánh dấu Paid. Nút kiểm tra lại có trạng thái disabled khi tải. Ảnh kiểm tra phát hiện nền trắng cũ làm chữ/nút quá nhạt, đã sửa cùng bộ token.
- Kiểm thử frontend: 64 test auth/checkout/wallet và 13 test payment return pass; typecheck, lint, Docker production build pass. Backend bổ sung hai API test thiếu policy/đổi version đều pass.
- Ảnh checkout và VNPay return đã đăng nhập dùng đơn/hold thật và sessionStorage chứa resource ID do script khôi phục; không giả lập API. Đây là kiểm tra màn khôi phục đơn, không phải bằng chứng toàn bộ thao tác mua bằng UI hoặc thanh toán thành công. Ảnh `before/checkout-without-browser-pointer-1440.png` là lần mở trực tiếp không có con trỏ browser, chỉ là trạng thái fallback; không tính là checkout thành công.
- Các ảnh payment-return không đăng nhập trong manifest public thực tế là màn login redirect. Xem `after/payment-return-auth-*.png` cho màn kết quả thật đã đăng nhập. Các ảnh sau sửa còn lại trong `after/`.

### Đồng bộ footer trong design

Lần đầu, `pencil.execute` bị chặn với lỗi `MCP tool call requires approval, but approval policy is never`. Sau khi quyền được mở lại, đã kiểm tra thành công đọc, chỉnh sửa và lưu qua MCP Pencil.

Đã đồng bộ `Site / Footer / Desktop` và `Site / Footer / Mobile` trong `design/ticketing.pen`; 31 instance dùng chung nhận bản footer mới. Desktop cao 178px. Bản mobile hiện kiểm tra ở 390px có liên kết điều khoản xuống hàng riêng và dòng doanh nghiệp xuống hai dòng, cao 342px; lần đọc Docker mới với font hiện tại cũng trả 342px (ảnh chụp ban đầu đo 278px trước khi font/layout xuống dòng). Đã chụp kiểm tra hai component và footer trên frame trang chủ, bỏ placeholder và lưu tài liệu thành công. Ảnh export trong `footer-design-desktop/` và `footer-design-mobile/`.

Các frame audit Docker dạng layer phẳng vẫn giữ nguyên làm bằng chứng lịch sử; cập nhật component không thay đổi những snapshot này. Đợt kiểm tra lại MCP chỉ đồng bộ footer, không thay đổi mã nguồn hoặc tạo thêm commit.
