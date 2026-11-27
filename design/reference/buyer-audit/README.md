# Ảnh Docker và design các chức năng người mua vé

Chụp ngày **27/11/2026**, múi giờ Asia/Ho_Chi_Minh. Giao diện tại **http://localhost:3000** được chụp trước khi dựng design từng màn. Không sửa mã nguồn ứng dụng.

- Bộ này: **64 bản màn hình**, gồm 54 bản Docker thật và 10 bản UI MFA với API demo do API setup thật lỗi 500.
- Bộ [buyer-state-audit](D:/ticketing-platform/design/reference/buyer-state-audit/capture-manifest.json): **18 bản**, gồm 6 bản thật và 12 bản phản hồi kiểm soát.
- Mỗi trạng thái có desktop 1440 × 1000 và mobile 390 × 844. Ảnh toàn trang có chiều cao theo nội dung.
- `*-viewport.png`: vùng nhìn ban đầu. `*-full.png`: toàn trang. `*.json`: nội dung và hình học dùng dựng layer chỉnh sửa được.
- `capture-manifest.json`: phân biệt `real-docker` và `existing-ui-fixture`. Không dùng ảnh API demo làm bằng chứng API hoạt động.
- QR, khóa thiết lập và mã khôi phục được che. Biểu mẫu reset có token kiểm tra chưa gửi; không xác nhận reset mật khẩu end-to-end.
- [ticketing.pen](D:/ticketing-platform/design/ticketing.pen) có 82 bản đối chiếu, 14 bản đề xuất và 2 frame hướng dẫn/UI Kit trong nhóm `Người mua / …`.
- [Báo cáo UI/API đầy đủ](D:/ticketing-platform/docs/reports/buyer-screens-design-audit.md) và [danh mục frame](D:/ticketing-platform/design/reference/buyer-audit/design-inventory.json).
- [Kết quả đối chiếu mã nguồn](D:/ticketing-platform/design/reference/buyer-audit/source-verification.json): 1.380 tệp production đã theo dõi không thay đổi so với lúc bắt đầu.

Các file nguồn `.pen` chỉ được đọc/sửa bằng Pencil MCP. Ảnh chụp là tài liệu tham chiếu; giao diện trong `.pen` là các layer text, control, icon, ảnh và vector chỉnh sửa được.
