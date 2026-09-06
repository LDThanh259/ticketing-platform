# Sprint 08 — Pilot hardening

**Trạng thái:** Forecast; không bắt đầu khi pilot profile chưa chốt  
**Outcome:** Hệ thống có evidence và vận hành đủ để quyết định Go/No-Go cho pilot.

## Điều kiện đầu vào

- Organizer/event/lịch/capacity pilot đã chốt.
- GA/reserved/VNPAY/ticket/check-in critical flow feature-complete.
- NFR và threat model đã review theo profile pilot.
- Production environment/provider contacts sẵn sàng.

## Phạm vi dự kiến

- Load/burst/soak/reconnect tests theo traffic model.
- Security/authorization/payment/check-in test và remediation Critical/High.
- Backup restore, DB/app failure và reconciliation drill.
- SLO dashboards, alerts, runbooks, on-call/escalation.
- Capacity/cost/headroom review.
- Accessibility/browser/device pilot matrix.
- Organizer/staff training và operational rehearsal.
- Go/No-Go checklist và rollback/communication plan.

## Ngoài phạm vi

- Tính năng mới không phải pilot blocker.
- Tuyên bố SLA vượt evidence.
- Active-active multi-region/offline scanner nếu chưa được phê duyệt.

## Demo/Drill

Chạy synthetic full purchase/check-in, load target + burst, kill/recovery scenario, payment reconciliation và incident tabletop.

## Exit criteria

- Không có Sev 0/1 hoặc Critical/High security finding chưa xử lý/accept có hạn.
- Inventory/payment/ticket invariants giữ dưới tải/failure.
- Restore/reconciliation và incident drill đạt RTO/RPO mục tiêu pilot.
- On-call/runbook/provider escalation sẵn sàng.
- Product, Engineering, Security và Operations ký Go/No-Go record.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
