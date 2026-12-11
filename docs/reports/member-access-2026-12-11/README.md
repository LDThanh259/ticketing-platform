# Thiết kế lại phân quyền thành viên · 11/12/2026

Panel `OrgMembersPage` chia Vai trò và Quyền riêng thành hai khối, dùng tên vai trò tiếng Việt, căn nút gỡ thống nhất và dùng radio Cho phép/Từ chối. Màn hình nhỏ tự xếp dọc; đóng panel trả focus về nút mở. Áp dụng hướng dẫn forms và form-factor-adaptation của Modern Web Guidance.

## Kết quả kiểm tra

- Frontend: 73 file, 756 test qua; typecheck, lint và build qua.
- Chrome tại 1440, 1024, 390 và 320px: không tràn ngang; các nút/select có vùng bấm tối thiểu 44×44px.
- Gán/gỡ vai trò và quyền, chọn hiệu lực bằng bàn phím, chỉ gửi khi bấm nút, focus sau đóng panel, dữ liệu rỗng, lỗi tải/thử lại, mã quyền dài và chữ 200% đều qua.
- Build còn cảnh báo chunk CreateEventPage trên 500kB, ngoài phạm vi thay đổi này.

Kiểm tra browser dùng production build tại localhost và dữ liệu minh họa. Toàn bộ API được chặn và giả lập, thao tác ghi chỉ lưu trong bộ nhớ; font Google được thay bằng stylesheet rỗng để kiểm tra độc lập mạng. Đây không phải kiểm tra tích hợp backend/production.

Ảnh: [Desktop](access-1440.png), [Mobile](access-390.png), [320px](access-320.png), [Chữ 200%](access-text-200.png). Kết quả máy đọc: [browser-verification.json](browser-verification.json).

Chạy lại khi có local preview ở cổng 5178:

```powershell
node production/frontend/scripts/verify-member-access.cjs
```

Script cần Playwright có Chrome; có thể đặt `PLAYWRIGHT_MODULE_PATH` tới module Playwright đã cài và `MEMBER_ACCESS_PREVIEW_URL` tới cổng localhost khác.
