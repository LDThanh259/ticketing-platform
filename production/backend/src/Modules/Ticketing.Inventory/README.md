# Ticketing.Inventory

Module kho vé & giữ chỗ (seat holding). **Đang là placeholder** — chưa có controller/service triển khai.

## Vai trò (thiết kế)

- Giữ chỗ (hold) vé theo thời gian khi user checkout (kết hợp spike `booking-concurrency`).
- Quản lý tồn kho vé theo TicketType / Show / section.
- Chống bán quá (oversell) thông qua cơ chế lock/atomic update.

## Hiện trạng

- `InventoryModuleExtensions.AddInventoryModule` chỉ trả về `services` — chưa đăng ký gì.
- Không có upstream dependency (theo `ModuleDependencyRules.md`).
- Các module downstream: **Booking → Inventory**.

## Kế hoạch mở rộng

Khi implement, thêm vào:
- `Api/` — Controllers
- `Application/` — use cases, commands, queries
- `Domain/` — aggregates, entities (vd `SeatHold`, `InventoryItem`)
- `Infrastructure/` — repositories, persistence

## Endpoints

Chưa có.
