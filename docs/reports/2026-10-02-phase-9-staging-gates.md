# Bàn giao gate staging/go-live — Phase 9 (Ticketing QR + Admission check-in)

**Ngày lập:** 2026-10-02
**Lập bởi:** agent triển khai Phase 9 (không có quyền chạy staging/production)
**Đọc kèm:** [report triển khai Phase 9](2026-10-02-phase-9-ticketing-admission-implementation.md), [readiness 2026-09-30](2026-09-30-phase-9-admission-readiness.md), [decision backlog](../product/decision-backlog.md), [runbook vận hành](../module-admission/04-runbook.md)

> **Trạng thái của MỌI mục dưới đây: `CHƯA THỰC HIỆN`.**
> Không có mục nào được đánh dấu đạt. Toàn bộ evidence hiện có chỉ là test **local** trên PostgreSQL 16
> (6 suite, 1134 test xanh) và một lần apply migration trên `ticketing_dev`. Local test **không** thay
> thế được gate dưới đây: nó không có multi-replica, không có dữ liệu thật, không có backup/restore,
> không có canary, không có người phê duyệt.

## Cách dùng tài liệu

Mỗi mục có: người phụ trách, điều kiện được tính là đạt, cách thu thập evidence, và trạng thái.
Người thực hiện điền **evidence** (link log/ticket/mã commit), **ngày** và **người ký** — không sửa mục
thành "đạt" mà không có evidence đính kèm. Khi một mục phụ thuộc quyết định owner, ghi rõ mã quyết định
vào cột evidence.

## 1. Parity spec ↔ runtime và diff client OpenAPI

| | |
|---|---|
| **Phụ trách** | API owner + Engineering |
| **Điều kiện đạt** | Mọi operation của `docs/api/openapi.yaml` khớp route runtime (path, method, body, status, auth, CSRF, `Idempotency-Key`); `npm run generate:api` sinh lại `src/shared/api.generated.ts` **không** tạo diff; diff được review và merge |
| **Evidence cần** | Output `npm run generate:api` + `git diff --exit-code -- src/shared/api.generated.ts`; link PR review mô tả các path sửa |
| **Phạm vi đã làm local** | `/check-ins`, hai endpoint assignment, `GET /me/tickets/{ticketId}/qr` và seat snapshot trong `Ticket` đã sửa theo D1/D7/D9/D12; client regenerate trong `c66d2e4` và `4dc3114`. **Các path khác của spec vẫn chưa rà toàn bộ.** |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 2. Phê duyệt của owner

| | |
|---|---|
| **Phụ trách** | Product (D1, D2, D3, D14, D15), Security/Identity (D4, D5, D6, D13), Operations (D8, D11) |
| **Điều kiện đạt** | 15/15 quyết định có `CHỐT:` + giá trị + ngày + nhóm duyệt trong [decision backlog](../product/decision-backlog.md); **hiện còn 10 mục `Còn mở`** (D2, D3, D4, D6, D7, D8, D11, D13, D14, D15) |
| **Cần chốt riêng cho Phase 9** | D4 (loại client scanner), D8 (mô hình assignment + provisioning owner), D11 (trạng thái `used` trên vé), D13 (ngưỡng vận hành, SLA thu hồi), D15 (refund có tự revoke vé không), D6 (kênh public key), D7 (cách phát QR) |
| **Evidence cần** | Link tới bảng "Lịch sử chốt" trong backlog, kèm người ký |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 3. Rehearsal migration trên PostgreSQL staging

| | |
|---|---|
| **Phụ trách** | Engineering + Data owner + Operations |
| **Điều kiện đạt** | Trên staging có **dữ liệu mô phỏng gần thật** (đơn, vé đã phát hành, check-in): apply `Booking → Ticketing → Admission` theo đúng `BootstrapPersistenceAsync`; xác nhận `20261002120000_InitialAdmissionSchema` là dòng cuối `__EFMigrationsHistory`; chạy **rollback ngược** và xác nhận guard khi bảng đã có dữ liệu; kiểm tra tương thích N-1 (app cũ chạy được trên schema mới); backup/restore thành công và đo thời gian |
| **Evidence cần** | Script up/down đã chạy (nguyên văn), ảnh/thống kê `rows` trước–sau, log backup/restore kèm thời gian, kết luận về guard (rollback bị chặn hay roll-forward) |
| **Phạm vi đã làm local** | Apply trên `ticketing_dev` (DB rỗng) thành công; `AdmissionMigrationRollbackTests` chạy up/down trên DB scratch. **Chưa có dữ liệu nghiệp vụ, chưa có N-1, chưa có backup/restore.** |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 4. Hai replica + 100 scanner đồng thời

| | |
|---|---|
| **Phụ trách** | Engineering + Operations |
| **Điều kiện đạt** | 100 request check-in **đồng thời** trên **≥2 replica** với cùng một vé: đúng **một** response `accepted`; replay **cùng** `Idempotency-Key` + cùng payload trả kết quả ổn định (không tạo bản ghi thứ hai); `Idempotency-Key` khác trên vé đã quét trả `TICKET_ALREADY_USED`; connection pool không bão hòa (`Npgsql 53300` là dấu hiệu fail) |
| **Evidence cần** | Kịch bản chạy (nguyên văn), log từ cả hai replica, đếm bản ghi `check_ins`, biểu đồ p95/p99 |
| **Phạm vi đã làm local** | `CheckInServiceTests` có case 100 lượt quét đồng thời trên **một** tiến trình/DB local. Đây không phải multi-replica và không phải bằng chứng về hành vi khi mất mạng giữa các request. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 5. QR: rotation, revoke key, mã lỗi, redaction

| | |
|---|---|
| **Phụ trách** | Security/Identity + Engineering |
| **Điều kiện đạt** | Xoay khóa thật: token ký bằng `kid` cũ vẫn verify được trong **toàn bộ** thời gian còn hạn (không chỉ current+previous — backlog đã cảnh báo điểm này); thu hồi khóa bị lộ khiến token ký bằng `kid` đó bị từ chối ngay; `INVALID_TOKEN`, `EXPIRED_TOKEN`, `WRONG_SHOW`, `kid` không biết đều bị từ chối với mã đúng; log/metric/audit **không** chứa raw token, chữ ký, mã đơn, ghế hay PII |
| **Evidence cần** | Bộ khóa thật (không dùng khóa dev), log verify của từng ca, output quét log grep tìm token, kết quả kiểm tra redaction |
| **Phạm vi đã làm local** | Test dùng key ring thật (sinh trong test) kiểm tra overlap `kid`, mã hết hạn/sai show/không biết `kid`, và một test khẳng định log không chứa raw token. **Chưa** có quy trình xoay khóa, HSM/secret manager, `iss`/`audience` đã duyệt. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 6. Auth / CSRF / từ chối chéo show trên staging

| | |
|---|---|
| **Phụ trách** | Security/Identity + Engineering |
| **Điều kiện đạt** | `POST /api/admission/check-ins` bắt buộc phiên hợp lệ và `X-XSRF-TOKEN`; thiếu CSRF → 403; không có phiên → 401 (401 **chỉ** dành cho staff auth); staff của org/show khác bị từ chối; assignment bị thu hồi → từ chối ở **request kế tiếp**; rate limit theo staff và theo IP |
| **Evidence cần** | Ma trận test trên staging (pass/fail từng ca), log 401/403 có mã lỗi, cấu hình CORS/CSRF của môi trường |
| **Phạm vi đã làm local** | `AdmissionEndpointContractTests` + `CheckInServiceTests` bao phủ 401/403/409/422/429, CSRF và revoke-immediate trên môi trường test. **Chưa** có CORS/CSRF thật của môi trường triển khai. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 7. Provisioning assignment, audit, rate limit, metrics, runbook

| | |
|---|---|
| **Phụ trách** | Operations + Security |
| **Điều kiện đạt** | Cấp và thu hồi assignment qua API `PrivilegedMfa` ghi đủ audit (actor, scope, thời điểm); thu hồi có hiệu lực ngay; rate limit đo được (120/phút/staff, 600/phút/IP) và 429 trả `Retry-After`; metric `ticketing.admission.check_in.scans` và `ticketing.admission.check_in.duration` phát ra đúng nhãn, **không** phát nhãn chứa PII; health check `ticketing:admission-qr` báo `ready`; retention 7 ngày xoá đúng bản ghi idempotency `Completed` và **không** xoá bản ghi `InProgress`; runbook [`04-runbook.md`](../module-admission/04-runbook.md) được Ops đọc và diễn tập; kênh báo động khi có quét sai liên tục, scanner lỗi, tỷ lệ `INVALID_TOKEN` tăng |
| **Evidence cần** | Ảnh chụp audit, metric từ hệ thống quan sát, log retention job, biên bản diễn tập sự cố kèm thời lượng và kết quả |
| **Phạm vi đã làm local** | `AdmissionOperationsTests` kiểm tra tên chính sách rate limit, cấu hình lấy từ `appsettings.json`, tên metric và số nhãn, retention (bản ghi cũ bị xoá, `InProgress` giữ, vòng lặp theo batch, 0 ngày = tắt), health check. **Chưa** có dashboard/alert thật, chưa có diễn tập. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 8. Consumer `payment.refunded` và đường revoke

| | |
|---|---|
| **Phụ trách** | Product + Finance + Engineering |
| **Điều kiện đạt** | Hoàn tiền → vé đã phát hành bị thu hồi **hoặc** không, tùy D15; hành vi phải nhất quán giữa outbox consumer và chính sách đã chốt, có log quan sát được; vé đã quét rồi mới bị hoàn thì xử lý được (giữ lịch sử check-in); không có race giữa revoke và check-in đang chạy |
| **Evidence cần** | Kịch bản hoàn tiền trên staging, log consumer, ảnh trạng thái vé trước/sau |
| **Phạm vi đã làm local** | `9551e92` đã commit consumer tự revoke (`Ticketing:RevokeOnRefund` chưa có). Đây là **lệch** với backlog (D15 `Còn mở`) và là điểm cần owner chốt, không phải hạng mục kỹ thuật đã xong. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 9. Staging smoke / canary và phê duyệt phát hành

| | |
|---|---|
| **Phụ trách** | Operations (smoke/canary) + Product, Security, Operations (phê duyệt) |
| **Điều kiện đạt** | Smoke script staging chạy qua từng bước; canary trên một cổng thật với lưu lượng thật; đường quay lại (roll-forward hoặc tắt route) đã diễn tập và đo thời gian; **ba chữ ký phê duyệt** |
| **Evidence cần** | Log smoke, kết quả canary kèm thời gian và tác động, biên bản phê duyệt có tên/ngày |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

---

## Kết luận

- **0/9 gate đạt.** Phase 9 **không** được đánh dấu complete; Admission **không** được gọi là production-ready.
- Ba hạng mục cần owner quyết định trước khi mục 2 có thể đóng: **D4**, **D8**, **D11**; thêm **D15** cho hành vi refund (mục 8).
- Hai mục có rủi ro cao nhất vì test local không bảo chứng được: **mục 3** (rollback khi đã có dữ liệu) và **mục 4** (multi-replica, 100 scanner).
- Với nhân sự hiện có, thứ tự hợp lý: mục 2 → mục 1 → mục 3 → mục 6 → mục 4 → mục 5 → mục 7 → mục 8 → mục 9.