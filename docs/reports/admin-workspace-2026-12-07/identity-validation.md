# Kiểm tra danh tính và dialog — 07/12/2026

Nguồn kiểm tra là bản local `http://127.0.0.1:5174`, có nhãn **Dữ liệu minh họa**. Các thao tác xác nhận trong kiểm tra trình duyệt đều được hủy; không gửi thay đổi nghiệp vụ.

- Baseline trước chỉnh sửa: typecheck, lint, 62 file Vitest / 637 test và build đạt. Build đã có cảnh báo chunk lớn hơn 500 kB. Log local: `.codex-scratch/admin-workspace-baseline/`.
- Năm route `users`, `roles`, `permissions`, `organizations`, `orgs`: 20 lượt kiểm tra tại 1440, 1024, 390, 320 px; mỗi trang có một `h1`, không tràn ngang toàn trang.
- 20 kiểm tra tương tác và reflow: menu người dùng bằng phím mũi tên/Esc; dữ liệu chi tiết có sẵn; Cancel nhận focus ở dialog nguy hiểm; Tab/Shift+Tab và trang nền inert; Esc trả focus; drawer mở đúng nhóm hiện tại, các nhóm mở độc lập, tài khoản cố định, danh sách cuộn; form tổ chức; xác nhận dùng chung nền sáng; chữ tăng 200%.
- Kết quả máy đọc: [identity-browser-results.json](identity-browser-results.json). 40 kiểm tra đạt, không có lỗi JavaScript.
- Unit/regression: sáu suite danh tính/UI đạt 36 test; sáu suite xác nhận và consumer đạt 65 test; suite theme ConfirmProvider đạt hai test. Các bộ này có phần giao nhau, không cộng thành tổng toàn repo. Scoped ESLint và typecheck đạt.

Dialog dùng `showModal()` / `close()` và sự kiện `cancel` / `close`. Trình duyệt quản lý focus và nội dung nền inert. Kiểm tra Tab cho phép chuyển đến thanh công cụ trình duyệt theo hành vi native; không cho phép focus sang điều khiển nền. jsdom chỉ kiểm tra vòng đời/sự kiện và lựa chọn focus ban đầu, còn hành vi native được kiểm tra trong Chrome.

Cây phân quyền và ma trận hiện có được giữ lại theo yêu cầu, thay vì thay bằng bảng phẳng trong frame minh họa. Các bộ lọc vai trò/quyền/tổ chức hoạt động trên toàn bộ danh sách mà API trả về; tìm kiếm người dùng vẫn dùng API phân trang hiện tại. `rowVersion`, phạm vi tổ chức, quyền và điều kiện MFA được giữ.

DTO thành viên hiện không có trạng thái tài khoản riêng, nên giao diện không suy diễn trạng thái tài khoản từ trạng thái membership. Nếu cần cột trạng thái tài khoản như thiết kế, bổ sung dữ liệu đó trong đợt backend tiếp theo.
