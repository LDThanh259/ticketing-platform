# Product decision backlog

**Cập nhật:** 2026-08-13

## Quyết định đã chốt

| ID | Quyết định | Trạng thái |
|---|---|---|
| PD-001 | Guest checkout có thể bật/tắt theo platform/event policy | Decided |
| PD-002 | Payment provider MVP là VNPAY | Decided |
| PD-003 | Thị trường/currency MVP là Việt Nam/VND | Decided |
| PD-004 | MVP hỗ trợ cả GA và reserved seating | Decided |
| PD-005 | Hold TTL là 15 phút theo database time | Decided |
| PD-006 | Late payment success không phát hành vé; chuyển `LateSuccessRefundPending` | Decided |
| PD-007 | Organizer/event review có thể cấu hình Required/Optional | Decided |

## Quyết định còn mở

### PD-008: Refund có mở lại inventory không?

**Mặc định tạm thời:** Không tự động mở lại.

Cần quyết định theo các yếu tố:

- Show đã bắt đầu hay chưa.
- Ticket là GA hay reserved seating.
- Lý do refund: customer request, event cancellation, fraud hoặc operational correction.
- Sales window còn mở không.
- Có hold/waitlist hoặc price revision mới không.

Phương án đề xuất để xem xét:

- Event cancelled: không mở lại.
- Fraud/chargeback: block inventory để operator review.
- Customer refund trước sales end: có thể mở lại theo event policy.
- Refund sau show start: không mở lại.

**Owner cần chỉ định:** Product + Finance + Operations.  
**Hạn chốt:** Trước khi triển khai refund production.

### PD-009: Quy mô và lịch pilot

Cần xác định:

- Organizer/event pilot.
- Ngày mở bán và ngày diễn ra.
- Tổng capacity và tỷ lệ GA/reserved.
- Expected concurrent viewers và peak booking RPS.
- Kênh payment VNPAY và sandbox/production onboarding deadline.
- Số cổng, scanner và điều kiện mạng check-in.
- SLA/support window trong ngày mở bán.

**Mặc định tạm thời:** Các số trong NFR là target thiết kế để benchmark, không phải cam kết.

**Owner cần chỉ định:** Product + Sales/Organizer + Engineering + Operations.  
**Hạn chốt:** Trước capacity planning và production readiness review.

## Các chi tiết cần làm rõ từ quyết định đã chốt

- Guest checkout được bật mặc định hay organizer phải opt-in?
- Guest xác minh bằng email, OTP điện thoại hay cả hai?
- Auto-publish áp dụng cho organizer đã trusted hay cho mọi organizer qua risk rules?
- SLA hoàn tiền của `LateSuccessRefundPending` và ai chịu phí.
- VNPAY integration mode, webhook/IPN contract và reconciliation schedule.

