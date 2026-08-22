# Ticketing.Payment

Module cổng thanh toán. **Đang là placeholder** — chưa có controller/service triển khai.

## Vai trò (thiết kế)

- Tích hợp cổng thanh toán (spike `vnpay` đã nghiên cứu VNPay).
- Tạo payment intent, nhận callback/webhook, xác nhận thanh toán thành công.
- Hoàn tiền (refund) khi hủy đơn.

## Hiện trạng

- `PaymentModuleExtensions.AddPaymentModule` chỉ trả về `services` — chưa đăng ký gì.
- Không có upstream dependency.
- Các module downstream: **Booking → Payment**.

## Kế hoạch mở rộng

Khi implement, thêm vào:
- `Api/` — Controllers
- `Application/` — use cases, commands, queries
- `Domain/` — aggregates (vd `Payment`, `PaymentTransaction`)
- `Infrastructure/` — gateway adapters (VNPay...), persistence

## Endpoints

Chưa có.
