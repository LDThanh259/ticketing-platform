# Definition of Ready

Một work item chỉ được kéo vào sprint khi đáp ứng các điều kiện liên quan dưới đây.

## Bắt buộc cho mọi task

- Mục tiêu và giá trị/issue cần giải quyết rõ ràng.
- Scope và ngoài scope được ghi.
- Acceptance criteria kiểm chứng được.
- Dependency/owner/blocker đã xác định.
- Estimate đủ nhỏ để hoàn thành trong sprint; task > 2 ngày đã chia.
- Không còn câu hỏi làm thay đổi căn bản implementation.

## API/backend

- Operation/error/idempotency/authorization contract đã có.
- Domain invariant và transaction boundary đã rõ.
- Migration/schema impact được xác định.
- Observability và failure behavior được ghi.

## Frontend

- UX flow, loading/empty/error states có mô tả.
- API/mock contract sẵn sàng.
- Responsive/accessibility expectations rõ.
- Analytics/telemetry và permission behavior được xác định.

## Security/payment/inventory

- Threat/abuse cases liên quan đã review.
- Không có secret/credential dependency chưa có owner.
- Retry/idempotency/concurrency behavior rõ.
- Test failure/race cases được liệt kê.
- Reviewer thứ hai đã được chỉ định.

## Spike

- Câu hỏi cần trả lời rõ.
- Timebox và options cần so sánh rõ.
- Dataset/measurement/scorecard được định nghĩa.
- Deliverable là evidence + decision/ADR, không chỉ prototype code.

## Ngoại lệ

Production incident work có thể bỏ qua DoR thông thường nhưng phải có incident record, owner, verification và follow-up debt.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
