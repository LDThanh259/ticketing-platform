# Ticketing.Admission

Module soát vé / cổng vào (admission control). **Đang là placeholder** — chưa có controller/service triển khai.

## Vai trò (thiết kế)

- Soát vé tại cổng: quét mã vé (QR) → validate còn hiệu lực → đánh dấu đã vào (used).
- Chống dùng lại vé (re-entry), hỗ trợ check-in ngoại tuyến khi cần.
- Thống kê lượng khách vào.

## Hiện trạng

- `AdmissionModuleExtensions.AddAdmissionModule` chỉ trả về `services` — chưa đăng ký gì.
- Dependencies: **Admission → Ticketing, Identity**.

## Kế hoạch mở rộng

Khi implement, thêm vào:
- `Api/` — Controllers
- `Application/` — use cases, commands, queries
- `Domain/` — aggregates (vd `CheckIn`, `AdmissionGate`)
- `Infrastructure/` — repositories, persistence, QR scanner adapter

## Endpoints

Chưa có.
