# Ticketing.Booking

Module giữ chỗ và checkout vé, triển khai trong `production/backend/src/Modules/Ticketing.Booking`.

## Trách nhiệm

- Tạo, đọc và hủy hold cho ghế hoặc vé GA; hỗ trợ idempotency.
- Báo giá và tạo Order từ hold, chụp giá, buyer consent và thông tin sự kiện tại checkout.
- Cung cấp truy vấn order; Payment quản lý thanh toán và xác nhận settlement.

## Tích hợp

- Catalog cung cấp trạng thái, giá và chính sách phí của hạng vé.
- Inventory giữ sức chứa, ghế và allocation ghế cho từng vé.
- Payment khởi tạo thanh toán và sở hữu luồng settlement order.
