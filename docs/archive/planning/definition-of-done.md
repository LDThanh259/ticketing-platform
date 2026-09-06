# Definition of Done

## Task hoàn thành

- Acceptance criteria pass.
- Code review và automated tests pass.
- Không có known Sev 0/1; Sev 2+ được ghi và có owner.
- API/schema/docs cập nhật nếu behavior thay đổi.
- Logs/metrics/traces không lộ PII/secret.
- Feature có loading/error/degraded behavior phù hợp.
- Security/authorization checks được test nếu có resource/user boundary.
- Migration và rollback/roll-forward được xác minh nếu có data change.

## Capability hoàn thành

- Happy path và failure path chạy integration/E2E.
- Concurrency/idempotency test cho booking/payment/check-in.
- Dashboard/alert/runbook tối thiểu.
- Performance không vượt budget hoặc có risk acceptance.
- Support/operations biết cách tra correlation ID và xử lý lỗi chính.
- Product chấp nhận demo theo acceptance criteria.

## Sprint hoàn thành

- Outcome chính được demo trên integrated environment.
- Deliverables liên kết được tới PR/test/ADR/dashboard.
- Carried-over/descoped items và lý do được ghi.
- Tài liệu sprint có review result.
- Backlog sprint sau được refinement theo evidence mới.

## Không được xem là Done

- Chỉ chạy trên máy developer.
- Code đã merge nhưng migration/contract/client chưa tích hợp.
- Chỉ có happy-path test cho payment/inventory.
- Feature bị tắt vĩnh viễn bằng flag mà không có enable plan.
- Có thao tác DB thủ công không có migration/audit/runbook.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
