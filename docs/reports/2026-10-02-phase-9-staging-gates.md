# Bàn giao gate staging/go-live — Phase 9 (Ticketing QR + Admission check-in)

**Ngày lập:** 2026-10-02
**Lập bởi:** agent triển khai Phase 9 (không có quyền chạy staging/production)
**Đọc kèm:** [report triển khai Phase 9](2026-10-02-phase-9-ticketing-admission-implementation.md), [readiness 2026-09-30](2026-09-30-phase-9-admission-readiness.md), [decision backlog](../product/decision-backlog.md), [runbook vận hành](../module-admission/04-runbook.md)

> **Trạng thái của MỌI mục dưới đây: `CHƯA THỰC HIỆN`.**
> Không có mục nào được đánh dấu đạt. Toàn bộ evidence hiện có chỉ là test **local** trên PostgreSQL 16
> (6 suite, **1160** test xanh, lần chạy `scripts/test.ps1` ngày 2026-10-02) và một lần apply
> migration trên `ticketing_dev`. Con số ở đây là của đúng lần chạy đó; report triển khai từng
> ghi 1134, 1151 và 1155 ở các lần chạy trước — đã thống nhất về 1160. Local test **không** thay
> thế được gate dưới đây: nó không có multi-replica, không có dữ liệu thật, không có backup/restore,
> không có canary, không có người phê duyệt.

> **Cập nhật 2026-10-02 (sau khi owner chốt).** Owner đã chốt D2, D3, D4, D6, D7, D8, D11, D13, D14
> và nguyên tắc D15 — gate 2 gần đóng hơn nhưng **chưa đóng**: D5 còn chờ Security ký tên chu kỳ/literals,
> D15 còn 2 câu hỏi con (hoàn một phần, hoàn sau check-in). Ba gate mới được thêm ở mục 12–14 cho
> đúng phần vừa hiện thực (fail-closed khóa QR, giữ khóa cũ, hoàn tiền thu hồi vé đã vào cổng).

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
| **Điều kiện đạt** | 15/15 quyết định có `CHỐT:` + giá trị + ngày + nhóm duyệt trong [decision backlog](../product/decision-backlog.md) |
| **Đã chốt (2026-10-02)** | D2 (không undo), D3 (hoãn stats API → FRONTEND-029), D4 (SPA same-origin cookie + CSRF), D6 (duyệt `ITicketQrKeyProvider`), D7 (endpoint QR riêng, `no-store`), D8 (Admission sở hữu assignment; Operations cấp qua admin API có MFA + audit), D11 (Admission sở hữu trạng thái đã quét; không có `CheckedIn` trên vé), D13 (120/phút/staff, 600/IP cho staging; giữ idempotency 7 ngày), D14 (027/028 nghiệm thu, 029 dừng), **D15 nguyên tắc** (refund hoàn tất vẫn thu hồi; giữ lịch sử Accepted; thu hồi token cho lần sau; ghi audit/manual-review; **không** dùng feature flag thay quyết định nghiệp vụ) |
| **Còn chặn** | **D5**: `iss`/`aud` theo môi trường đã thống nhất, nhưng **Security chưa ký tên** literals và chu kỳ xoay 90 ngày. **D15 còn 2 câu hỏi con** cần Product + Finance: hoàn **một phần**, và hoàn tiền **sau khi** đã check-in |
| **Evidence cần** | Link tới bảng "Lịch sử chốt" trong backlog, kèm người ký |
| **Trạng thái** | **CHƯA THỰC HIỆN** (11/15 đã có phê duyệt; 2 mục còn chặn nêu trên) |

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
| **Phạm vi đã làm local** | Test dùng key ring thật (sinh trong test) kiểm tra overlap `kid`, mã hết hạn/sai show/không biết `kid`, và một test khẳng định log không chứa raw token. **Chưa** có quy trình xoay khóa, HSM/secret manager, `iss`/`audience` đã duyệt. Từ D5 chốt: key `Retired` **bắt buộc** khai `NotAfter` (app không khởi động nếu thiếu) — xem gate 13. |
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
| **Điều kiện đạt** | Hoàn tiền → vé đã phát hành bị thu hồi theo D15 đã chốt; hành vi phải nhất quán giữa outbox consumer và chính sách, có log quan sát được; **vé đã quét rồi mới bị hoàn**: dòng `check_ins` còn nguyên, vé bị thu hồi, `TokenVersion` tăng, có dòng audit `ticket.revoked_after_checkin` để rà; không có race giữa revoke và check-in đang chạy; **trước khi bật consumer ở quy mô thật phải chứng minh vé đã hoàn không dùng lại được** |
| **Evidence cần** | Kịch bản hoàn tiền trên staging (kèm kịch bản vé ĐÃ check-in), log consumer, ảnh trạng thái vé trước/sau, truy vấn `audit_logs` |
| **Phạm vi đã làm local** | Consumer `payment.refunded` gọi `TicketRevoker` (không có `Ticketing:RevokeOnRefund`). **Đã hiện thực theo D15 đã chốt**: hỏi Admission qua `IAcceptedTicketLookup` → vé đã vào cổng vẫn bị thu hồi, giữ nguyên `check_ins`, ghi audit `ticket.revoked_after_checkin` + log cảnh báo, đếm ở `TicketRevocationResult.RevokedAfterCheckIn`; có test PostgreSQL thật cho cả hai nhánh (đã/nhưng chưa check-in). **Chưa** chạy trên staging; **chưa** có chính sách cho hoàn một phần và hoàn sau check-in (xem gate 14). |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 9. Staging smoke / canary và phê duyệt phát hành

| | |
|---|---|
| **Phụ trách** | Operations (smoke/canary) + Product, Security, Operations (phê duyệt) |
| **Điều kiện đạt** | Smoke script staging chạy qua từng bước; canary trên một cổng thật với lưu lượng thật; đường quay lại (roll-forward hoặc tắt route) đã diễn tập và đo thời gian; **ba chữ ký phê duyệt** |
| **Evidence cần** | Log smoke, kết quả canary kèm thời gian và tác động, biên bản phê duyệt có tên/ngày |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

---

## 10. Ví vé và máy quét trên thiết bị thật

| | |
|---|---|
| **Phụ trách** | Product + Operations |
| **Điều kiện đạt** | FRONTEND-027/028 chạy trên điện thoại/máy quét thật của cổng: cookie phiên sống qua reload, CSRF tự động, đồng hồ lệch 1–2 phút vẫn quét được; vé **GA không có ghế** hiển thị đúng (không suy diễn từ `seatLabel = null`); vé đã quét hiển thị `TICKET_ALREADY_USED` + mốc lần quét đầu |
| **Evidence cần** | Ảnh màn hình thật + log của 1 ca vận hành |
| **Phạm vi đã làm local** | Test component (27 test) chạy trên jsdom. **Chưa** chạy trên thiết bị thật. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 11. Dữ liệu thật ở cổng và đối soát sau mở bán

| | |
|---|---|
| **Phụ trách** | Operations + Data owner |
| **Điều kiện đạt** | Sau ít nhất một suất diễn thật: đối soát số vé đã quét (`check_ins`) với số vé bán; kiểm tra không có vé quét trùng; kiểm tra retention 7 ngày xoá đúng và **không** xoá lịch sử `check_ins`; xác nhận quyền truy cập `check_ins`/`audit_logs` đúng người |
| **Evidence cần** | Báo cáo đối soát, truy vấn SQL kèm thời điểm chạy, danh sách người được cấp quyền đọc |
| **Phạm vi đã làm local** | **Không có.** Dữ liệu local là dữ liệu test. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 12. Fail-closed khi hỏng cấu hình khóa QR (D6)

| | |
|---|---|
| **Phụ trách** | Engineering + Operations |
| **Điều kiện đạt** | Cố ý làm hỏng cấu hình khóa trên staging (thiếu key, hai key `Active`, PEM hỏng): mọi lần quét trả **503 `QR_KEYS_UNAVAILABLE`**, **không** phải "vé sai", **không** phải "từ chối vào cổng"; health check báo đỏ; sau khi sửa cấu hình, **thử lại cùng `Idempotency-Key`** phải xử lý bình thường; scanner hiển thị "chưa xác nhận, gọi quản trị viên cổng" |
| **Evidence cần** | Log từng request trong lúc hỏng cấu hình, ảnh màn hình scanner, log sau khi sửa + xác nhận key idempotency không bị kẹt |
| **Phạm vi đã làm local** | `CheckInServiceTests.BrokenKeyRing_FailsClosedWithA503_AndLeavesTheScanRetryable` trên PostgreSQL thật; test FE cho 503. **Chưa** diễn tập trên staging với người thật. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 13. Xoay khóa trên môi trường thật và hạn key cũ (D5)

| | |
|---|---|
| **Phụ trách** | Security/Identity + Engineering |
| **Điều kiện đạt** | Xoay khóa trên staging: key mới `Active`, key cũ `Retired` **có `NotAfter`**; mọi vé đã phát QR trước đó vẫn quét được đến đúng mốc đó; deploy thiếu `NotAfter` bị **từ chối khởi động** (không phải chạy rồi mới hỏng); sau mốc thì chuyển `Revoked` và xác nhận token cũ bị từ chối với `EXPIRED_TOKEN` |
| **Evidence cần** | Cấu hình hai đợt deploy (kèm `NotAfter`), log verify, ảnh kết quả quét vé cũ trước/sau mốc |
| **Phạm vi đã làm local** | Test key ring: key `Retired` thiếu `NotAfter` bị từ chối; token ký bằng key cũ vẫn verify trong overlap và hết hiệu lực sau `NotAfter`. Công thức mốc đã ghi trong runbook mục 4. |
| **Trạng thái** | **CHƯA THỰC HIỆN** |

## 14. Hoàn tiền một phần và hoàn tiền sau check-in (D15, còn chặt)

| | |
|---|---|
| **Phụ trách** | Product + Finance |
| **Điều kiện đạt** | Hai câu hỏi con của D15 có quyết định bằng văn bản: (a) hoàn **một phần** thì vé nào bị thu hồi — hiện tại **mọi** `payment.refunded` đều thu hồi **toàn bộ** vé của order; (b) hoàn tiền **sau khi** đã check-in thì xử lý tài chính ra sao. Chốt xong mới được bật consumer ở quy mô thật; nếu phủ nhận chính sách hiện tại thì phải chứng minh vé đã hoàn không dùng lại được |
| **Evidence cần** | Quyết định ký + kịch bản kiểm thử cho từng nhánh |
| **Phạm vi đã làm local** | **Không có chính sách nên code không tự quyết**; hành vi hiện tại đã được ghi rõ trong report và runbook mục 7 |
| **Trạng thái** | **CHƯA THỰC HIỆN (đang chờ owner)** |

---

## Kết luận

- **0/14 gate đạt.** Phase 9 **không** được đánh dấu complete; Admission **không** được gọi là production-ready.
- Gate 2 gần đóng: **11/15 quyết định đã có phê duyệt**; còn **D5** (chờ Security ký chu kỳ/literals) và **D15** (hai câu hỏi con ở gate 14).
- Hai mục có rủi ro cao nhất vì test local không bảo chứng được: **mục 3** (rollback khi đã có dữ liệu) và **mục 4** (multi-replica, 100 scanner).
- Với nhân sự hiện có, thứ tự hợp lý: mục 2 → mục 1 → mục 3 → mục 6 → mục 4 → mục 5 → mục 7 → mục 8 → mục 9.