# Ticketing.Booking

Module đặt vé & checkout. **Đang là placeholder** — chưa có controller/service triển khai.

## Vai trò (thiết kế)

- Tạo giỏ hàng / đơn đặt (order) gồm nhiều vé.
- Checkout: giữ chỗ (Inventory) → thanh toán (Payment) → xác nhận.
- Xử lý timeout giữ chỗ, hết hạn thanh toán.

## Hiện trạng

- `BookingModuleExtensions.AddBookingModule` chỉ trả về `services` — chưa đăng ký gì.
- Dependencies: **Booking → Inventory, Payment, Identity**.

## Kế hoạch mở rộng

Khi implement, thêm vào:
- `Api/` — Controllers
- `Application/` — use cases, commands, queries
- `Domain/` — aggregates (vd `Order`, `OrderLine`)
- `Infrastructure/` — repositories, persistence

## Endpoints

Chưa có.
