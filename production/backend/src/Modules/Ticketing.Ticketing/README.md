# Ticketing.Ticketing

Module sinh mã vé & vòng đời vé. **Đang là placeholder** — chưa có controller/service triển khai.

## Vai trò (thiết kế)

- Sinh mã vé (ticket code / QR) sau khi đơn thanh toán thành công.
- Quản lý vòng đời vé: issued → used → expired / refunded.
- Giao vé cho khách hàng (email/SMS qua module Notification).

## Hiện trạng

- `TicketingModuleExtensions.AddTicketingModule` chỉ trả về `services` — chưa đăng ký gì.
- Dependencies: **Ticketing → Booking, Inventory**.

## Kế hoạch mở rộng

Khi implement, thêm vào:
- `Api/` — Controllers
- `Application/` — use cases, commands, queries
- `Domain/` — aggregates (vd `Ticket`, `TicketCode`)
- `Infrastructure/` — repositories, persistence, QR generation

## Endpoints

Chưa có.
