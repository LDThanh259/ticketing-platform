# Bản nháp câu hỏi owner dự án — 2026-10-21

**Chưa gửi.** Không có deadline nào bên dưới là SLA đã được owner chấp thuận. Hạn đề xuất: 17:00 theo Asia/Bangkok (UTC+07:00). Không trả lời đồng nghĩa quyết định còn mở; không tự xem im lặng là duyệt.

Liên quan: [kế hoạch](2026-10-21-remediation-plan.md), [prompt sửa](2026-10-21-fix-agent-prompts.md).

| ID | Câu hỏi cần trả lời | Người trả lời đề xuất | Hạn đề xuất | Bằng chứng/đầu ra cần nhận; tác động nếu chưa có |
|---|---|---|---|---|
| Q1 | Production đang chạy commit, image digest, topology và config nào? Có Compose overlay/secret provisioning ngoài repo cho auth certificate, QR key và frontend không? | Tech Lead + Operations | 22/10/2026 | Deployment manifest đã bỏ giá trị bí mật, SHA/digest, vị trí secret và người có quyền; chưa có thì không kết luận stock Compose tương đương production. [Workflow](../../.github/workflows/ci.yml), [Compose](../../production/docker-compose.yml) |
| Q2 | Policy provider/currency dài hạn có giữ PD-002/003 (VNPAY/VND) hay cần thay đổi? Ai duyệt, ngày hiệu lực và onboarding sandbox/live cho từng provider? | Product + Finance + Payment owner | 22/10/2026 | Quyết định có version, supported currencies/provider matrix và owner; FIX-009 còn mở phần policy/go-live. Theo cập nhật 21/10, PayPal sandbox được ưu tiên để kiểm thử ngay; VNPAY tạm ngưng tới khi có sandbox. Q2 không chặn các PayPal sandbox tests, nhưng phải có trước khi đổi policy/provider/currency production. [Backlog](../product/decision-backlog.md), [registration](../../production/backend/src/Modules/Ticketing.Payment/PaymentModuleExtensions.cs) |
| Q3 | Ai phụ trách sửa allocation sau order hết hạn? Có xác nhận giữ lịch sử order/seat snapshot, cho phép buyer mua lại ghế đã release và cách xử lý late payment không? | Backend lead + Product + QA | 22/10/2026 | Người nhận FIX-001, policy và regression “checkout → expiry → mua lại”; tiếp tục tái hiện kỹ thuật trong lúc chờ, không tự xóa lịch sử. [Allocation](../../production/backend/src/Modules/Ticketing.Booking/Infrastructure/Persistence/BookingDbContext.cs), [settlement](../../production/backend/src/Modules/Ticketing.Payment/Application/PaymentSettlementService.cs) |
| Q4 | Quy mô pilot, sales window, GA/reserved mix, peak viewers/RPS, số scanner, điều kiện mạng và SLO được duyệt là gì? | Product + Organizer/Sales + Operations | 23/10/2026 | Traffic model, thiết bị/dataset, latency/error budgets và chủ thể duyệt; chưa có thì load-test chỉ đo kịch bản, không công bố đạt capacity/SLA. [NFR](../requirements/non-functional.md), [PD-009](../product/decision-backlog.md) |
| Q5 | Refund một phần, refund sau check-in, mở lại inventory và ai chịu phí/SLA late-success đã chốt tới đâu? | Product + Finance + Operations | 23/10/2026 | Policy theo case và quy trình exception/override/audit; giữ mặc định hiện hành, không mở rộng refund/reopen ngoài quyết định. [D15/PD-008](../product/decision-backlog.md), [manual review](../runbooks/payment-manual-review.md) |
| Q6 | Offline đã được phép go-live ở môi trường nào? Ai chấp nhận revoke sau bundle, timestamp client và xử lý conflict/attribution khi nhiều máy quét cùng vé? | Product + Security + Admission Ops | 23/10/2026 | Approval phạm vi, người đối soát, training/runbook và bằng chứng diễn tập; chưa có thì có code offline không đồng nghĩa được bật production. [PD-011](../product/decision-backlog.md), [runbook](../module-admission/04-runbook.md) |
| Q7 | Bằng chứng staging gần nhất ở đâu, gắn commit nào: purchase E2E, provider webhook/refund, nhiều replica, migration/restore/rollback và tải? Ai sở hữu gate còn thiếu? | QA lead + Operations + Payment owner | 26/10/2026 | Báo cáo/artefact đã che bí mật, môi trường, ngày, pass/fail/skip; thiếu gate nào ghi chưa xác minh, không thay bằng health check. [Test strategy](../testing/test-strategy.md), [CI](../../.github/workflows/ci.yml) |
| Q8 | Ai sở hữu nâng runtime trước 10/11/2026 và retention? Có duyệt lịch .NET 10 candidate 30/10, staging 03/11, production 06/11 không? Finance xác nhận thời hạn giữ payment/PII/audit, backup và legal review khi nào? | Engineering manager + Operations + Finance/Accounting | 22/10/2026 cho owner/lịch runtime; 26/10/2026 cho lịch retention review | Tên owner, lịch và kế hoạch dự phòng; retention chưa chốt thì không tự xóa dữ liệu tài chính. [ADR-009](../adr/009-backend-stack.md), [retention](../runbooks/payment-data-retention.md) |

## Mẫu phản hồi

```text
ID câu hỏi:
Quyết định / phần còn mở:
Người chịu trách nhiệm và người duyệt:
Ngày hiệu lực / hạn hoàn tất:
Link bằng chứng (đã bỏ secrets/PII):
Ảnh hưởng tới FIX / VERIFY:
```

Nếu quá hạn, người điều phối ghi “chưa trả lời”, nhắc owner qua kênh được cho phép và điều chỉnh lịch có căn cứ. Tài liệu này không cho phép tự gửi email/Slack hoặc triển khai production.
