# Sửa luồng người mua · 27/11/2026

## 1. MFA và schema Identity

- Bảng chuẩn là `identity.user_tokens`, `identity.user_claims`, `identity.user_logins`.
- Nguyên nhân HTTP 500: migration Auth ban đầu tạo ba bảng dưới `auth`; migration chuyển schema trước đây chỉ xử lý `public`. Runtime đã dùng `identity` nên không tìm thấy bảng. FK của bảng cũ còn trỏ `auth.users`.
- Forward migration `RepairIdentityUserStores` chạy sau lịch sử Auth, chuyển bảng và sequence, sửa FK sang `identity.users`. Nếu hai bảng tương ứng cùng có dữ liệu, migration dừng và rollback để operator giải quyết; không ghi đè khóa MFA. Không chuyển runtime về schema cũ.
- Bốn kiểm thử PostgreSQL thật đều pass, không skip: fresh bootstrap, legacy preservation, canonical preservation, conflict rollback. Kiểm tra thêm ghi recovery token/claim và cascade khi xóa user trên DB kiểm thử riêng.
- Docker local: MFA setup/confirm/status, login challenge/TOTP, login bằng recovery code, regenerate và disable đều thành công. Kiểm tra token tồn tại trong `identity.user_tokens`. Bằng chứng chỉ lưu route/status: `design/reference/buyer-fixes/mfa-real.json`; không lưu secret hoặc recovery code.
- Docker ban đầu có `Identity__Mfa__Enabled=false`. Kiểm thử login challenge dùng override local bật cờ này; môi trường triển khai cần bật MFA theo cấu hình vận hành.

`auth.openiddict_*` là các bảng OpenIddict riêng đang được code quản lý. Bản sửa này xử lý các user stores của ASP.NET Identity, không di chuyển OpenIddict hoặc xóa các bảng legacy khác ngoài phạm vi lỗi MFA.
