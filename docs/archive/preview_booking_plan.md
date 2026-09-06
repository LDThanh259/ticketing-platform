# PoC 02: Customer Preview và mô phỏng đặt vé

> **Phạm vi:** Proof of Concept nhằm kiểm chứng việc tái sử dụng map definition cho góc nhìn khách hàng và mô phỏng luồng đặt vé. API trong tài liệu không xử lý concurrency, payment hoặc inventory production.

Tài liệu này ghi nhận kế hoạch bổ sung **Customer Preview Mode**, xem thông tin khu vực vé khi hover/click và API giả lập đặt vé.

PoC dùng Razor và JavaScript thuần để mô phỏng nhanh. Kiến trúc production là **SPA-first**, còn SSR chỉ được giữ cho authentication flow khi cần. Xem [`architecture/rendering-strategy.md`](architecture/rendering-strategy.md).

> **Giới hạn quan trọng:** `BookedSeats += Quantity` rồi lưu file JSON chỉ phù hợp demo đơn tiến trình. Không dùng cơ chế này để chứng minh chống overbooking hoặc xử lý nhiều request đồng thời.

---

### Phase 1: Cập nhật Models & Backend API Endpoint

1. **`ZoneModel.cs`**:
   - Bổ sung `TotalSeats` (mặc định 100).
   - Bổ sung `BookedSeats` (mặc định 0).

2. **`BookTicketRequest.cs`**:
   - `ZoneId`: ID của khu vực cần đặt.
   - `Quantity`: Số lượng vé (1 - 10 vé).
   - `CustomerName`: Tên người mua.
   - `CustomerPhone`: Số điện thoại người mua.

3. **`MapEditorController.cs`**:
   - EndPoint `[HttpPost] BookTicket([FromBody] BookTicketRequest request)`:
     - Kiểm tra tồn tại của Zone.
     - Kiểm tra số lượng ghế trống còn lại (`TotalSeats - BookedSeats`).
     - Cộng `BookedSeats += request.Quantity`.
     - Lưu trạng thái mới vào `map_data.json`.
     - Trả về mã vé `BOOK-XXXXXX`, tên zone, tổng tiền, thời gian đặt và thông tin xác nhận.

---

### Phase 2: Nâng cấp Front-End Konva Engine & Chế độ Preview

1. **Chế độ Chuyển đổi Navbar Header**:
   - Thêm nút chuyển đổi Segmented Control trên `_Layout.cshtml`:
     - 🛠 **Chế độ Biên Tập (Editor Mode)**
     - 👁 **Chế độ Xem Trước (Customer Preview Mode)**

2. **Konva Canvas ở Chế độ Customer Preview**:
   - Khóa tính năng vẽ, thêm/sửa đỉnh và drag anchor points.
   - Hover Zone: Render hiệu ứng viền phát sáng (Glow), đổi cursor thành `pointer`, hiển thị Rich Tooltip gồm: Tên Zone, Giá vé, Số ghế còn trống (Ví dụ: "Còn 85/100 ghế").
   - Click Zone: Mở **Modal Đặt Vé (Booking Drawer)**.

3. **Modal Đặt Vé (Ticket Booking Modal)**:
   - Hiển thị thông tin tổng quan Zone chọn.
   - Chọn số lượng vé với nút `+` / `-`, tự động tính tổng tiền.
   - Form nhập tên người đặt & số điện thoại.
   - Bấm **"Xác Nhận Đặt Vé"** $\rightarrow$ Gọi API `/MapEditor/BookTicket`.
   - Hiển thị **Vé Giữ Chỗ (Booking Receipt)** với mã QR giả lập và thông tin mã vé thành công.

---

### Phase 3: Kiểm thử & Hoàn thiện

1. Biên dịch và kiểm tra API `dotnet build`.
2. Test quy trình: Chuyển sang Chế độ Người dùng $\rightarrow$ Hover hiển thị thông tin $\rightarrow$ Click chọn Zone $\rightarrow$ Đặt 2 vé $\rightarrow$ API cập nhật số ghế trống còn lại.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
