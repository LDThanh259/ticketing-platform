# Roadmap MVP theo sprint một tuần

**Trạng thái:** Planning baseline  
**Cập nhật:** 2026-08-13  
**Giả định:** Một squad cross-functional; capacity cụ thể chưa chốt

## 1. Mục tiêu release

Đạt một vertical product có thể pilot:

```text
Organizer tạo/publish event
→ Customer chọn GA hoặc reserved seat
→ Hold 15 phút
→ Order + VNPAY
→ Ticket
→ Check-in online
```

## 2. Các sprint

| Sprint | Outcome | Maturity |
|---|---|---|
| [00](sprints/sprint-00-technical-validation.md) | Kiểm chứng stack đã chọn và chốt locking/token handling/VNPAY | Detailed |
| [01](sprints/sprint-01-foundation.md) | Production scaffold, CI, DB và BFF session chạy end-to-end | Detailed |
| [02](sprints/sprint-02-catalog.md) | Organizer tạo và publish event/show/GA offering | Forecast |
| [03](sprints/sprint-03-ga-booking.md) | Customer browse, hold GA 15 phút và tạo order | Forecast |
| [04](sprints/sprint-04-vnpay.md) | Thanh toán VNPAY sandbox, webhook và late-success queue | Forecast |
| [05](sprints/sprint-05-ticketing-checkin.md) | Phát hành ticket và check-in online | Forecast |
| [06](sprints/sprint-06-reserved-seating.md) | Reserved-seat inventory và customer seat selection | Forecast |
| [07](sprints/sprint-07-map-editor.md) | Map Editor production, versioning và publish map | Forecast |
| [08](sprints/sprint-08-pilot-hardening.md) | Security/load/DR/observability và pilot readiness | Forecast |

## 3. Milestones

- **M0 – Architecture validated:** Sprint 00.
- **M1 – Platform foundation:** Sprint 01.
- **M2 – GA purchase sandbox:** Sprint 04.
- **M3 – Admission complete:** Sprint 05.
- **M4 – Reserved seating complete:** Sprint 07.
- **M5 – Pilot candidate:** Sprint 08.

## 4. Planning rules

- Chừa 20% capacity mỗi sprint cho review, integration, defect và work không dự kiến.
- Task lớn hơn hai ngày phải chia nhỏ hoặc spike trước.
- Mỗi sprint phải có test, telemetry và documentation tasks tương ứng.
- Payment/inventory/auth changes luôn cần ít nhất hai người review.
- Không bắt đầu Sprint 02 nếu Sprint 00 ADR quan trọng và Sprint 01 foundation chưa đạt exit criteria.
- Forecast Sprint 02–08 được điều chỉnh sau mỗi sprint review.

## 5. Các quyết định có thể thay đổi roadmap

- Quy mô/lịch pilot.
- Frontend framework và BFF/IdP.
- Kết quả PostgreSQL concurrency benchmark.
- VNPAY onboarding, IPN/refund capability và SLA.
- Refund-to-inventory policy.
- Team capacity, skill và môi trường triển khai.

## 5.1. Runtime upgrade deadline

.NET 9 kết thúc hỗ trợ ngày 10/11/2026. Roadmap phải bổ sung một compatibility/upgrade epic đủ sớm để kiểm thử, canary và production rollout trước mốc này. Không được đưa pilot hoặc production kéo dài qua ngày hết hỗ trợ mà chưa có runtime được hỗ trợ thay thế.

## 6. Reporting

Mỗi sprint review ghi:

- Outcome achieved/not achieved.
- Demo evidence.
- Completed/carried-over/descoped items.
- Defects và technical debt mới.
- Metrics/test evidence.
- Quyết định/ADR thay đổi.
- Forecast sprint tiếp theo.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
