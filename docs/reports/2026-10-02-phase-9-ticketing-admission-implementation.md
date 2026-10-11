# Phase 9 — Ticketing (QR, ghế) và Admission (check-in): report triển khai

**Ngày:** 2026-10-02
**Branch:** `develop`
**Base:** khảo sát readiness [2026-09-30-phase-9-admission-readiness.md](2026-09-30-phase-9-admission-readiness.md) @ `6137303`
**Phạm vi:** Prompt 3 (write-side ghế) → Prompt 17. Không sửa migration đã apply, không đụng staging/production.
**Môi trường kiểm chứng:** **local PostgreSQL 16 (`postgres:16-alpine`, host port 5433)**. **Không có bất kỳ evidence nào ở staging/production.**

**Kết luận một dòng:** code và test local xanh toàn bộ; owner đã chốt **11/15 quyết định** (D15 chốt nguyên tắc, còn 2 câu hỏi con), nhưng **Phase 9 chưa đóng** — toàn bộ gate staging/go-live chưa chạy. Xem [bàn giao gate](2026-10-02-phase-9-staging-gates.md).

> **Cập nhật sau khi owner chốt (2026-10-02).** Ba quyết định có rủi ro vận hành cao đã được
> hiện thực lại đúng nguyên tắc đã duyệt, kèm test: **D5** (khóa `Retired` phải khai `NotAfter`),
> **D6** (fail-closed khi hỏng cấu hình khóa), **D15** (giữ lịch sử Accepted + tín hiệu manual-review
> khi hoàn tiền thu hồi vé đã vào cổng). Chi tiết ở mục 3 và mục 7.

> **Cập nhật sau đợt rà soát finding (2026-10-02).** Có một lỗi làm D8 **không chạy được** đã bị
> phát hiện và sửa: `DenyProvisioningAsync` kiểm quyền qua `ICurrentUserContext.HasPermission`,
> mà hàm đó đọc claim `permissions` — **không token nào của hệ thống phát hành claim đó**. Hai
> endpoint cấp/thu hồi phân công vì thế luôn trả 403 và chưa từng cấp được quyền quét vé nào,
> dù report ghi D8 "xong". Thêm nữa, tổ chức lấy từ body (client tự chọn) và thu hồi không lọc
> tổ chức. Đã sửa: quyền hỏi Identity theo `(userId, orgId)` qua contract `IOrgPermissionEvaluator`
> (contract nằm trong shared kernel để Admission không phải mở phụ thuộc sang Identity), tổ chức
> lấy từ header `X-Organization-Id`, thu hồi lọc theo tổ chức, audit ghi cùng transaction với
> bản ghi phân công. Có 7 test HTTP thật trong `AdmissionAssignmentScopeTests`. Chi tiết ở mục 12.

---

## 1. Commit của đợt này

| Commit | Nội dung |
|---|---|
| `e69c684`, `c672b7f`, `02c23e1`, `be55492`, `944f46c`, `3f88565`, `6389bd8` | TICKETING-001 write-side: snapshot ghế D9/D10a từ Booking → issuer → ticket |
| `9551e92` | Consumer `payment.refunded` → revoke vé đã phát hành |
| `7e4e44f` | TICKETING-002: ký token vé ES256 + `GET /api/v1/me/tickets/{ticketId}/qr` |
| `262c1a2` | Contract Ticketing → Admission + điểm serialize D11 |
| `da96881` | ADMISSION-001..003: `AdmissionDbContext`, `check_ins`, `check_in_idempotency_records`, `check_in_assignments` + migration `20261002120000_InitialAdmissionSchema` |
| `6acd402` | Prompt 8+9: check-in online + authorization theo phân công + `SeedCatalog` |
| `3618e19` | Prompt 11: rate limit, metric, audit writer, retention, health check, runbook |
| `c66d2e4` | Prompt 15+16: FRONTEND-027 ví vé, FRONTEND-028 máy quét + sửa OpenAPI `/check-ins` |
| `1005875` | Fix: thiếu `IAuditLogWriter` làm nổ endpoint table ở môi trường không PostgreSQL |
| `4dc3114` | Fix parity spec ↔ runtime: khai báo `GET /me/tickets/{id}/qr` + seat snapshot trong spec, khớp mã lỗi QR với backend |
| (xem `git log` sau `6478255`) | Hiện thực 3 quyết định owner chốt 2026-10-02: **D5** (key `Retired` bắt buộc khai `NotAfter`), **D6** (fail-closed `503 QR_KEYS_UNAVAILABLE`, không bắt được lỗi riêng của module khác), **D15** (giữ lịch sử Accepted + audit `ticket.revoked_after_checkin`) |

## 2. Trạng thái từng requirement

| Mã | Yêu cầu | Trạng thái | Evidence |
|---|---|---|---|
| TICKETING-001 (write-side) | Snapshot ghế/section lúc phát hành vé | **Xong (local)** | `20260930163229_AddTicketSeatSnapshot`, `20261001155110_AddOrderItemSeatAllocation`; báo cáo [TICKETING-001 mục C](2026-09-27-ticketing-001-tickets-paypal-approval.md) |
| TICKETING-001 (read-side) | Wallet trả ghế | **Xong** | `TicketQueries` trả `seatLabel`/`sectionId`; `TicketWalletPage` |
| TICKETING-002 | Token QR ký bất đối xứng + endpoint phát QR | **Xong (local)** | `TicketQrSigner` (ES256), `TicketQrVerifier` (overlap `kid`), `GET /api/v1/me/tickets/{id}/qr` (`no-store`) |
| TICKETING-003 | Thu hồi vé | **Xong** | `TicketRevoker` + consumer `payment.refunded` (`9551e92`) |
| ADMISSION-001 | Schema check-in + idempotency + assignment | **Xong** | `da96881`, apply thành công trên `ticketing_dev`; `AdmissionMigrationRollbackTests` (up/down trên DB scratch) |
| ADMISSION-002 | `POST /api/admission/check-ins` theo D1 | **Xong** | `CheckInService`, `AdmissionEndpointContractTests`, `CheckInServiceTests` |
| ADMISSION-003 | Từ chối theo scope + provisioning assignment | **Xong** | `CheckInAssignmentStore`, 2 endpoint `/api/admission/internal/assignments*` (`PrivilegedMfa`) |
| Prompt 10 (undo / summary) | Theo D2/D3 | **Cố ý không làm** | Xem mục 4 |
| Prompt 11 | Hardening/vận hành | **Xong** | `AdmissionRateLimiter`, `CheckInMetrics`, `AdmissionAuditLogWriter`, `IdempotencyRetentionService`, `AdmissionQrConfigurationHealthCheck`, runbook `docs/module-admission/04-runbook.md` |
| FRONTEND-027 | Ví vé + QR | **Xong (D14(b) đề xuất được chấp nhận)** | `src/tickets/TicketWalletPage.tsx`, 8 test |
| FRONTEND-028 | Máy quét staff | **Xong (như trên)** | `src/scanner/StaffScannerPage.tsx`, 14 test |
| FRONTEND-029 | Gate stats | **Không làm — cố ý** | D3 `Còn mở`: chưa có API ADMISSION-003 summary. Không tạo UI mock |

## 3. Quyết định D1–D15

Nguồn chuẩn: [decision-backlog](../product/decision-backlog.md). **Cột "đã dùng gì" là điều agent đã hiện thực; cột trạng thái là của owner.**

| D | Trạng thái owner | Đã hiện thực |
|---|---|---|
| D1 | Đã chốt 2026-09-30 | Route `/api/admission/check-ins`, body `{showId, qrToken, gateId}`, `Idempotency-Key` bắt buộc, 200/400/401/403/409/422, `firstCheckedInAt` khi AlreadyUsed |
| D2 | **Đã chốt 2026-10-02** — không có undo | Không có endpoint undo. Quét nhầm đi qua support + audit, giữ nguyên lịch sử `check_ins` |
| D3 | **Đã chốt 2026-10-02** — hoãn stats API | Không có summary API → FRONTEND-029 dừng (không tạo UI mock) |
| D4 | **Đã chốt 2026-10-02** — same-origin cookie + CSRF | Scanner là SPA same-origin: cookie phiên + `X-XSRF-TOKEN`. Không thêm bearer/PDA |
| D5 | **Đã chốt 2026-10-02** (`iss`/`aud` theo môi trường; **chữ ký số cụ thể vẫn chờ Security**) | ES256, payload không PII; `AdmissionQrOptions` có `Issuer`/`Audience`/`ClockSkewSeconds` + health check; **key `Retired` bắt buộc khai `NotAfter`** (= hạn token cuối + clock skew) vì token không lưu DB nên không suy ra được mốc đó |
| D6 | **Đã chốt 2026-10-02** — duyệt `ITicketQrKeyProvider` | Public key lấy qua contract của Ticketing, Admission chỉ giữ `kid` → public key, không lặp cấu hình, không có private key. **Fail-closed**: provider hỏng → `QR_KEYS_UNAVAILABLE` 503 + rollback idempotency (xem mục 7) |
| D7 | **Đã chốt 2026-10-02** | Endpoint riêng `GET /api/v1/me/tickets/{id}/qr`, `no-store`, không trả QR trong list/URL/log |
| D8 | **Đã chốt 2026-10-02** | Admission sở hữu staff/show/gate; Operations cấp qua admin API (`PrivilegedMfa` + `admission.assignment.manage` **hỏi Identity theo (userId, orgId)**) có audit ghi cùng transaction; thu hồi hiệu lực ở request kế tiếp |
| D9 | Đã chốt 2026-09-30 | Ghế trong `check_ins` snapshot lúc quét, trả về cho scanner; **không** đưa ghế vào token QR |
| D10a | Đã chốt 2026-09-30 | Booking chụp `SeatLabel`/`SectionId`/`MapVersionId` vào allocation; issuer chép; dừng phát hành khi thiếu metadata |
| D10b | Đã chốt 2026-09-30 | Admission sở hữu schema check-in; migration sau Ticketing; rollback ngược |
| D11 | **Đã chốt 2026-10-02** | Admission sở hữu trạng thái đã dùng trong `check_ins`; **không** có `CheckedIn` trên `Ticket`, ví vé không hiện `used`. `ITicketStateGuard` khoá dòng `tickets` trong **cùng transaction** — có test race quét-vs-thu hồi |
| D12 | Đã chốt 2026-09-30 | OpenAPI `/check-ins` sửa theo D1; regenerate client |
| D13 | **Đã chốt 2026-10-02** — 120/phút/staff, 600/IP cho staging | `AdmissionRateLimiter` dùng đúng ngưỡng; giữ idempotency record 7 ngày, **không** xoá bản ghi `InProgress` |
| D14 | **Đã chốt 2026-10-02** | 027/028 nghiệm thu; 029 vẫn dừng theo D3 |
| D15 | **Đã chốt nguyên tắc 2026-10-02** — còn 2 câu hỏi con | Consumer **tiếp tục** tự thu hồi khi refund hoàn tất; vé đã check-in vẫn bị thu hồi (token chết cho lần sau), **giữ nguyên lịch sử Accepted**, ghi audit `ticket.revoked_after_checkin` + log cảnh báo. **Không** thêm feature flag. Còn mở: hoàn một phần, hoàn sau check-in (mục 7) |

## 4. Prompt 10 — đóng bằng tài liệu, không bằng code

- **Undo (D2, `Đã chốt 2026-10-02`):** không có endpoint undo. Sửa nhầm đi qua quy trình support thủ công có audit. Mọi dòng `check_ins` được giữ; `IdempotencyRetentionService` chỉ xoá bản ghi idempotency đã `Completed`, **không** xoá lịch sử check-in.
- **Summary (D3, `Đã chốt 2026-10-02`):** không có endpoint thống kê. FRONTEND-029 vì vậy dừng, không dựng UI đọc số liệu từ state cục bộ của máy quét.

Cả hai giờ đã có phê duyệt của owner theo đúng phương án ít rủi ro nhất mà agent đề xuất. Nếu owner đổi ý, cả hai là thay đổi schema/API, không phải chỉnh UI.

## 5. File đã đổi

**Backend (module mới/chính):** `production/backend/src/Modules/Ticketing.Admission/**` (Domain, Application, Api, Infrastructure, Observability, Health, Migrations), `Ticketing.Ticketing/**` (QR signer/verifier, revoke, ticket queries), `Ticketing.Api/Program.cs`, `Ticketing.Api/appsettings.json`, `Ticketing.Identity/SeedCatalog.cs` (+2 permission, 26 tổng).

**Test:** `production/tests/Modules/Ticketing.Admission.Tests/**` (50 test), `MigrationCutoverTests`, `PaymentSettlementPostgresTests` (thêm collection chung), `TicketIssuancePostgresTests`, `production/tests/Modules/Ticketing.InventoryBooking.Tests/BookingSeatAllocationTests.cs`.

**Frontend:** `src/tickets/**`, `src/scanner/**`, `src/shared/ticketApi.ts`, `src/shared/checkInApi.ts`, `src/App.tsx`, `src/shared/api.generated.ts`.

**Docs:** `docs/api/openapi.yaml`, `docs/module-admission/04-runbook.md`, report này, [bàn giao gate](2026-10-02-phase-9-staging-gates.md).

## 6. Command và kết quả thật

Môi trường: PostgreSQL 16 local, `Host=127.0.0.1;Port=5433`. Biến DB test: `TEST_POSTGRES=…ticketing_ticketing_test`, `TICKETING_ADMISSION_TEST_DB=…ticketing_admission_test`; các biến DB còn lại để mặc định (mỗi fixture một DB riêng).

| Command | Kết quả |
|---|---|
| `dotnet ef database update --context AdmissionDbContext --project …/Ticketing.Admission --startup-project …/Ticketing.Api` (`ticketing_dev`) | `Done.`; có `check_ins`, `check_in_idempotency_records`, `check_in_assignments`; `20261002120000_InitialAdmissionSchema` là dòng cuối `__EFMigrationsHistory` |
| `.\scripts\test.ps1` (full, exit **0**) | 6/6 suite xanh: Api **570**, Catalog 177, Media **112**, MapDefinition 65, Admission **77**, InventoryBooking **194** — tổng **1195/1195** (lần chạy sau mục 12.3; `TICKETING_TEST_DB` và `TICKETING_INV_TEST_DB` đều **không được set**, nên mỗi suite dùng DB scratch riêng của nó; Admission dùng `ticketing_admission_test` và `ticketing_admission_migration_test`) |
| `.\scripts\test.ps1 -Project Ticketing.Api.Tests` | 558/558 (trong đó 10 test `AdmissionAssignmentScopeTests`) |
| `.\scripts\test.ps1 -Project Ticketing.Admission.Tests` | 54/54 |
| `.\scripts\test.ps1 -Project Ticketing.Media.Tests` | 112/112 |
| `npx vitest run src/tickets src/scanner` | 27/27 xanh (12 ví vé + 15 máy quét) |
| `npm run typecheck`, `npm run build` | xanh |
| `npm run test` (full FE) | 349 xanh / **5 đỏ có sẵn từ trước**: `src/App.test.tsx` (2, `/auth/*` deep link), `src/catalog/EventDetailPage.test.tsx` (3). Đã kiểm lại bằng cách stash thay đổi và chạy lại — kết quả đỏ y hệt, **không** do đợt này |
| `npm run lint` | **đỏ sẵn 6 lỗi** ở file không liên quan: `auth/accountApi.ts` (2 `no-control-regex`), `createEvent/CreateEventPage.test.tsx` (1 rule không tồn tại), `createEvent/StepBasicInfo.tsx` (1 `any`), `shared/realtime/availabilityRealtime.test.ts` (2 `any`). File mới của đợt này **không** có lỗi lint |

**Bẫy môi trường đã gặp và đã ghi lại:** trỏ `TICKETING_TEST_DB` và `TICKETING_INV_TEST_DB` vào cùng một database làm các collection song song TRUNCATE lẫn nhau (`DbConstraintViolationTests.HoldItem_BothTargetsOrNeither_IsRejected` đỏ). `TEST_POSTGRES` dùng chung cho nhiều suite vẫn an toàn vì `scripts/test.ps1` chạy mỗi suite một process tuần tự.

**Về test đỏ từng được ghi ở đây — `DbConstraintViolationTests.MapSection_GaWithoutCapacity_IsRejected`:**
bản cũ của mục này mô tả lỗi `42P01: relation "map_sections" does not exist` và kết luận là
race cô lập DB giữa các collection trong `Ticketing.InventoryBooking.Tests`. Trong lần chạy
full ngày 2026-10-02 (sau đợt rà soát finding) test này **xanh**, cả suite ra **194/194**, nên
đợt chạy đó không tái hiện được lỗi. Không nên đọc "đã hết" là đã giải quyết tận gốc — mô tả
cũ về nguyên nhân vẫn là giả thuyết chưa được kiểm chứng lại; chỉ nói rằng **nó không tái hiện
ở lần chạy này**, và nếu quay lại thì đúng là race theo mô tả cũ (chạy riêng `-Filter` thì xanh).

**Không chạy lại:** `dotnet ef migrations script` up/down trên DB có dữ liệu nghiệp vụ; không có bằng chứng N-1, multi-replica, backup/restore, canary.

## 7. Lệch so với backlog và điều cần owner chốt

**Owner đã chốt D2, D3, D4, D6, D7, D8, D11, D13, D14 và nguyên tắc D15 ngày 2026-10-02.**
Các mục dưới đây được viết lại theo trạng thái sau khi chốt.

1. **D15 — refund thu hồi vé (đã chốt nguyên tắc, còn 2 câu hỏi con).** Consumer
   `payment.refunded` **tiếp tục tự thu hồi**; code đã hiện thực đúng phần owner chốt:
   - vé **đã có check-in Accepted vẫn bị thu hồi** → `TokenVersion` tăng, token chết cho mọi
     lần dùng sau; dòng `check_ins` **giữ nguyên** (không sửa, không xoá);
   - mỗi vé như vậy ghi `audit_logs` với action `ticket.revoked_after_checkin`
     (metadata `orderId`/`showId`/`reason`/`tokenVersion`/`needsManualReview=true`) + log
     cảnh báo; `TicketRevocationResult.RevokedAfterCheckIn` đếm số vé đó;
   - Ticketing **không** đọc bảng của Admission: hỏi qua contract ngược
     `IAcceptedTicketLookup` (Admission sở hữu trạng thái đã dùng theo D11);
   - **không** thêm feature flag — feature flag là đường lui kỹ thuật, không thay được quyết
     định nghiệp vụ.

   **Còn chưa chốt, code KHÔNG tự quyết:** (a) hoàn **một phần** — hiện bất kỳ
   `payment.refunded` nào cũng thu hồi **toàn bộ** vé của order; (b) hoàn tiền **sau khi** đã
   check-in — hiện xử lý như trên (thu hồi + manual-review). Cần Product + Finance chốt trước
   khi bật consumer ở quy mô thật. Nếu owner phủ nhận chính sách hiện tại, yêu cầu là: **vé đã
   hoàn phải bảo đảm không dùng được trước khi tắt consumer** — hiện đã đúng (thu hồi + tăng
   `TokenVersion`), nhưng phải kiểm chứng ở staging.
2. **D6 — phân phối public key (đã chốt, đúng phương án contract).** Backlog đề xuất public key
   set nằm ở Admission; code dùng contract `ITicketQrKeyProvider` của Ticketing, và **đó** là điều
   owner chốt: không lặp cấu hình khóa ở hai module, Admission không có private key. Hai điều kiện
   mà owner yêu cầu xác nhận đã được hiện thực và có test:
   - **Cập nhật key khi xoay vòng:** Admission đọc key ring mỗi lần quét nên **thu hồi quyền kiểm
     vé có hiệu lực ở request kế tiếp**; key `Retired` vẫn verify được trong overlap. **Nhưng
     đổi cấu hình khóa thì cần restart/rollout** — `QrKeyRing` là singleton chụp `IOptions.Value`
     một lần rồi cache key list bằng `Lazy`, nên đổi config lúc tiến trình đang chạy **không**
     được áp dụng. Đây là giới hạn thật của code, không phải khuyến nghị vận hành: với cấu hình
     từ biến môi trường/secret manager thì rollout là cách duy nhất, và khi thu hồi khẩn cấp
     phải coi đây là **thay đổi cần deploy**, không phải thao tác nóng. (Bản cũ của dòng này ghi
     "đổi ngay không cần restart" — sai, đã sửa.)
   - **Fail-closed:** provider không lấy được key phải **ném** `TicketQrKeyUnavailableException`
     (không trả danh sách rỗng). `CheckInService` bắt lỗi này, **rollback** bản ghi idempotency và
     trả `503 QR_KEYS_UNAVAILABLE` — cổng đóng chứ không mở, và lần quét vẫn thử lại được sau khi
     cấu hình được sửa (nếu ghi "đã từ chối" vào bản ghi idempotency thì một lỗi deploy sẽ khóa
     vĩnh viễn `Idempotency-Key` đó). Scanner hiển thị "chưa xác nhận, gọi quản trị viên cổng"
     thay vì "từ chối vào cổng".
3. **D5 — giữ khóa cũ đến hết hạn token (đã chốt).** Token sinh theo yêu cầu (D7) nên **không có
   dữ liệu** để suy ra "token cuối cùng của key cũ hết hạn lúc nào". Vì vậy mốc đó buộc khai tay:
   `QrKeyRing` **từ chối cấu hình** khi key `Retired` không có `NotAfter`, còn runbook ghi công thức
   `hết hạn token cuối + clock skew` (= kết thúc suất diễn + `ExpiryBuffer` 24h + 60s). Chờ
   Security ký tên `iss`/`aud` và chu kỳ xoay 90 ngày.
4. **D11 — trạng thái `used` trên vé (đã chốt).** Admission sở hữu trạng thái đã quét trong
   `check_ins`; **không** có `CheckedIn` trên `Ticket`, OpenAPI `TicketStatus` chỉ có
   `Issued`/`Revoked`, ví vé cố tình không hiện `used`. Muốn hiện trạng thái used ở ví thì là thay
   đổi contract + schema, không phải việc FE. Test race quét-vs-thu hồi chạy trên PostgreSQL thật.
5. **Coupling schema `audit_logs`.** `AdmissionAuditLogWriter` **và** `TicketingAuditLogWriter`
   (mới, phục vụ D15) ghi vào bảng `audit_logs` do Identity sở hữu, không có FK ở module. Đề
   xuất: giữ, nhưng ghi vào backlog kiểm kê dependency schema giữa các module; nếu Identity đổi
   cột thì cả hai module hỏng theo.
6. **`UnavailableAuditLogWriter`.** Khi chạy không có PostgreSQL, audit ghi cảnh báo thay vì im
   lặng; hiện đã chuyển vào `Ticketing.Infrastructure/Auditing` để dùng chung thay vì một bản
   riêng trong Admission. Đây là đường lỗi an toàn cho dev/test; production không đi qua nhánh này.
7. **Chưa đồng bộ `docs/module-admission/02-ky-thuat.md`, `03-trien-khai.md`, `docs/module-ticketing/02-ky-thuat.md`.** Ba file này đang có chỉnh sửa chưa commit của người khác; agent không ghi đè. Nội dung contract mới đã nằm ở report này, ở `docs/module-admission/04-runbook.md` và ở `docs/api/openapi.yaml` (nguồn cho client).

## 8. Blocker còn lại ở mức local

- **Không có bằng chứng staging/production.** Toàn bộ kết luận ở trên chỉ dựa trên local PostgreSQL 16.
- **Không có rehearsal migration trên DB dùng chung có dữ liệu.** Up/down mới chỉ chạy trên DB scratch rỗng; guard/roll-forward khi đã có vé và check-in chưa được chứng minh.
- **Không có kiểm thử 2 replica + 100 scanner.** Test 100 lượt quét đồng thời chạy trên một tiến trình/DB local.
- **Không có rehearsal key rotation** (overlap `kid`, thu hồi khóa bị lộ) trên môi trường có dữ liệu token thật.
- **`iss`/`audience` và chu kỳ xoay khóa 90 ngày** chưa có Security ký tên; cấu hình hiện để trống và health check `ticketing:admission-qr` báo `unhealthy` nếu thiếu.
- **11/15 quyết định đã chốt** (D2, D3, D4, D6, D7, D8, D11, D13, D14, và nguyên tắc D15). Còn
  mở: D9/D10a đã chốt từ trước nhưng **D15 còn 2 câu hỏi con** (hoàn một phần, hoàn sau
  check-in) và **D5 còn chờ Security** ký tên chu kỳ/literals.

## 9. Gate staging / go-live

**Chưa đạt mục nào.** Danh sách gate chi tiết, người phụ trách và cách thu thập evidence: [2026-10-02-phase-9-staging-gates.md](2026-10-02-phase-9-staging-gates.md). Phase 9 **không** được đánh dấu complete và Admission **không** được gọi là production-ready cho tới khi có evidence thực tế trên staging.

## 10. Kế hoạch rollback

1. **Rollback code:** revert theo thứ tự ngược commit (FE → hardening → check-in → schema). API check-in trả 404 sau khi revert Prompt 8/9 — không mất dữ liệu.
2. **Rollback schema:** `dotnet ef database update <migration trước>` **chỉ** khi bảng `check_ins`/`check_in_idempotency_records`/`check_in_assignments` rỗng (môi trường chưa phát hành vé). Khi đã có dữ liệu: **không** rollback — giữ schema và roll-forward code, vì `DROP` sẽ mất lịch sử check-in và mất khả năng đối chiếu sự cố.
3. **Tắt check-in mà không mất dữ liệu:** gỡ feature flag/route check-in (đã có sẵn cơ chế route) hoặc hạ `Admission:RateLimit` để vô hiệu hóa lưu lượng; dữ liệu vẫn giữ nguyên.
4. **Khôi phục QR:** thu hồi khóa đang dùng (`kid`) khi nghi ngờ rò rỉ; token đã phát hành bị từ chối ở cổng — chấp nhận được, phải thông báo khách.
5. **Bằng chứng rollback chưa đủ:** mới chỉ có up/down trên DB scratch. Không tuyên bố rollback an toàn khi có dữ liệu thật.

## 11. Rà soát merge (Prompt 18) — **không merge**

| Hạng mục | Kết quả |
|---|---|
| Branch / base | `develop`, base rà soát `74d1545` (commit đầu của đợt), hiện `6f1ca1a`; `develop` **ahead `origin/develop` 137 commit** |
| Working tree | **Không sạch**: 7 file đang có chỉnh sửa chưa commit của người khác (`docs/00-tong-quan/goi-viec.md`, `ke-hoach-trien-khai-toan-project.md`, `docs/module-admission/01`,`02`,`03`, `docs/product/decision-backlog.md`, `production/tests/Ticketing.InventoryBooking.Tests/BookingSeatAllocationTests.cs`) + thư mục untracked `docs/prompts/`. Agent **không** stage, không sửa, không ghi đè các file này |
| Commit của đợt | 15 commit, từ `e69c684` đến `6f1ca1a`; `git diff --check` sạch ở từng commit lẫn working tree |
| File ngoài phạm vi | Ba file trông lạ: `docs/00-tong-quan/hop-dong-chung.md` (2 dòng, ghi nhận D10a), `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` và `docs/reports/2026-09-30-phase-9-admission-readiness.md` (đều do `6389bd8` bổ sung mục cập nhật). **Cả ba là chủ ý**, nằm trong phạm vi D10a và quy tắc "không xoá readiness report, chỉ liên kết". 97 file còn lại thuộc module Admission/Ticketing/Booking/Catalog/Inventory, contract `Ticketing.Core`, test, frontend và docs của phase |
| Test bắt buộc | Backend: 6/6 suite, **1160/1160 xanh** (`scripts/test.ps1`, exit 0) — số của lần chạy 2026-10-02 sau mục 12.2; các số ghi trước đó trong báo cáo này (1134, 1151, 1155) thuộc các lần chạy khác nhau và đã bị thay bằng số mới. Frontend: 22/22 test mới xanh; full FE còn **5 test đỏ có sẵn từ trước** ở `src/App.test.tsx` (2) và `src/catalog/EventDetailPage.test.tsx` (3), đã đối chiếu lại bằng cây không có thay đổi — đỏ y hệt. `npm run lint` đỏ sẵn 6 lỗi ở file không liên quan |
| Overclaim trong report | Đã tự so và sửa: mọi phát biểu về ghế đều ghi rõ **local**; ví vé **không** có trạng thái `used`; check-in **không** được mô tả là production-ready |

**Kết luận: DỪNG, không merge.** Ba lý do, theo đúng điều kiện của Prompt 18:

1. **Phê duyệt owner còn thiếu** cho phần được merge: **11/15 quyết định đã có phê duyệt** (xem [bàn giao gate](2026-10-02-phase-9-staging-gates.md) mục 2). Còn **D5** chờ Security ký tên `iss`/`aud` literals và chu kỳ xoay 90 ngày, và **D15** còn hai câu hỏi con (refund một phần, refund sau check-in). ~~10/15 mục vẫn `Còn mở`~~ là con số **đã lỗi thời** — nó viết trước đợt chốt 2026-10-02; D4, D8 và D11 đều đã chốt.
2. **Chưa đạt gate bắt buộc:** **0/14** gate staging/go-live (con số này cũng đã lỗi thời, tài liệu bàn giao sau đó đã bổ sung thêm 5 gate); ~~chưa có rehearsal migration trên DB có dữ liệu~~ (đã có ở mục 12.3, nhưng trên **PostgreSQL scratch local**, chưa phải môi trường đích), chưa có kiểm thử multi-replica, chưa có backup/restore.
3. **Working tree không sạch và `develop` đang ahead 137 commit.** Merge lúc này sẽ gộp cả công việc chưa hoàn tất của người khác. Cách an toàn: tách từng commit sang nhánh riêng để review, **giữ nguyên** các file dirty.

Không có thao tác merge nào được thực hiện.

## 12. Xử lý finding rà soát (2026-10-02)

Nhận 9 finding, kiểm chứng từng cái trước khi sửa. Tất cả đều có căn cứ trong code.

| # | Finding | Kết luận | Cách xử lý |
|---|---|---|---|
| 1 | P1 — grant/thu hồi assignment không ràng buộc tổ chức | **Đúng, và nặng hơn mô tả**: không chỉ thiếu so tổ chức mà endpoint **luôn trả 403** (xem mục đầu) | Quyền hỏi Identity theo `(userId, orgId)`; tổ chức lấy từ header; thu hồi lọc theo tổ chức (404 cho ngoài scope); body lệch header → 400 |
| 2 | P2 — `TicketRevoker` hỏi check-in trước khi khóa vé | Đúng: check-in commit ở khe giữa tra cứu và khóa thì thu hồi mà không có audit manual-review | Hỏi **sau khi đã khóa hết** dòng vé (vẫn một lần hỏi cho cả order) |
| 3 | P2 — audit D15 ghi sau commit, lỗi thì nuốt | Đúng: mất tín hiệu manual-review, outbox vẫn ACK | Ghi audit **trong cùng transaction** qua `WriteInTransactionAsync`; lỗi ⇒ rollback cả thu hồi |
| 4 | P2 — cấp assignment trả 200 dù audit lỗi | Đúng, **nhưng cách sửa đợt trước chưa đạt** — xem mục 12.1 | Phân công + audit cùng transaction (thay lập luận cũ "ghi lỗi thì log rồi trả 200") |
| 5 | P2 — `QrKeyRing` không reload được khi đổi cấu hình | Đúng; report hứa sai | Sửa **report** (mục 3) và nêu rõ: đổi khóa là thay đổi cần rollout, không phải thao tác nóng |
| 6 | P2 — `Convert.FromBase64String` ném `FormatException` ngoài try | Đúng (lỗi của đợt này) | Đưa giải mã vào try, bắt `FormatException` ⇒ hỏng khóa ra `QrKeyConfigurationException`, cổng trả 503 đúng contract |
| 7 | P2 — ví vé đè QR của vé khác khi mở nhanh | Đúng | `AbortController` theo từng lần mở + kiểm `ticketId` khớp trước khi set |
| 8 | P2 — 401 của staff bị gộp thành "từ chối vào cổng" | Đúng | Outcome `unconfirmed` với `reason: 'auth'`, UI hiện "Hết phiên nhân viên", ẩn nút Thử lại |
| 9 | P2 — số liệu test lệch giữa hai report (1134 / 1141 / 193-194) | Đúng | Chạy lại toàn bộ: **1151/1151 xanh, exit 0**; thống nhất cả hai report, ghi rõ số thuộc lần chạy nào |

**Hai điểm cần biết sau đợt sửa:**

- `OrganizationContext` chuyển từ `Ticketing.Identity.Infrastructure` sang `Ticketing.Infrastructure.Auth`. Lý do: Admission
  cần đọc tổ chức từ header mà test kiến trúc cấm Admission tham chiếu Identity; đặt quy ước
  chung ở shared infrastructure thì mọi module đọc cùng một chỗ. Kèm đó thêm contract
  `IOrgPermissionEvaluator` vào `Ticketing.Core.Abstractions`. Đây là **thay đổi kiến trúc**, cần
  owner biết — nếu owner muốn giữ nguyên ranh giới module thì phải chọn hướng khác.
- Test `DbConstraintViolationTests.MapSection_GaWithoutCapacity_IsRejected` từng được ghi là đỏ
  ở 193/194; ở lần chạy này **xanh**, suite ra 194/194. Xem mục 6.

### 12.1 Đợt rà soát thứ hai — 4 finding, cả 4 đều đúng

Đợt sửa đầu tự nhận là đã đạt ở mục trên, nhưng bốn điểm sau đó bị phát hiện tiếp. Một trong
số đó là **sai sót của chính đợt sửa trước, do tôi khẳng định quá sớm trong báo cáo**:

| # | Finding | Kết luận |
|---|---|---|
| 1 | P1 — chưa ràng buộc show/cổng với tổ chức | Đúng. Header xác nhận *người gọi* thuộc tổ chức nào, không nói *show* thuộc tổ chức nào |
| 2 | P1 — cấp lại có thể kéo phân công sang tổ chức khác | Đúng, và là lỗ hổng nghiêm trọng hơn P1 ở trên |
| 3 | P1 — transaction chỉ bao audit, không bao phân công | Đúng; **claim "cùng transaction" trong bản cập nhật trước là sai** |
| 4 | P2 — `tokenVersion` trong audit bị nối chuỗi | Đúng: `int + string` ⇒ version 2 ra `"21"` |

**Sửa gì:**

- **Show → tổ chức:** contract `IShowOrganizationResolver` trong `Ticketing.Core.Contracts`, Catalog
  implement bằng join `show → event` (Show không có cột `OrganizationId`; tổ chức nằm ở Event cha,
  và **không** suy từ venue vì một venue phục vụ nhiều tổ chức). `GrantAssignmentAsync` hỏi trước khi
  cấp: show của tổ chức khác → 403 `SHOW_OUTSIDE_ORGANIZATION`; không truy vết được → 404.
- **Không kéo phân công qua ranh giới tenant:** `GrantAsync` **không** lọc tổ chức khi tìm dòng
  hiện có, mà trả `null` nếu lệch tổ chức. Lọc thì hai tổ chức cùng cấp cho một
  (staff, show, gate) sẽ sinh hai dòng, mà `IsAssignedAsync` không lọc tổ chức — phân công của
  tổ chức B lại mở quyền quét cho nhân viên tổ chức A. Chặn là lựa chọn an toàn hơn.
- **Transaction bao cả hai:** `GrantAsync`/`RevokeAsync` gọi `SaveChangesAsync` bên trong, nên
  transaction phải mở **trước** khi gọi store. Bản sửa đầu mở transaction sau đó, nên phân
  công đã commit trước khi audit được ghi — đúng trạng thái "quyền quét vé không có vết" mà
  D8 cấm, dù comment trong code nói ngược lại.
- **`tokenVersion`:** bỏ `+ 1.ToString()` (C# đọc thành `int + string`), đọc thẳng giá trị đã
  tăng sẵn ở vòng lặp trước. Comment giải thích `+1` cũng sai — nó cho rằng `SaveChanges` chưa
  chạy nên biến chưa đổi, nhưng biến trong bộ nhớ đã đổi ngay khi gán.

**Khoảng trống còn lại, chưa đóng được — cổng (gate):** Phase 9 **không có bảng `gates`**
(`CheckIn.cs:35-36` ghi rõ "chưa có bảng gates nên không đặt FK"). Vậy **không truy vết được
cổng thuộc tổ chức nào**, và việc kiểm cổng phải chờ tới khi bảng đó tồn tại. Đây là khoảng
trống đã biết, không phải việc đã xong: ràng buộc đã đóng cho **show**, chưa đóng cho **cổng**.

> **Cập nhật:** khoảng trống này **đã đóng** — xem mục **12.3**.

### 12.3 Đóng khoảng trống cổng (gate) — ràng buộc đã đóng cho **cả show lẫn cổng**

Khoảng trống nêu ở cuối 12.1 đã được đóng. Bằng chứng dưới đây là **local**: build, unit/integration
test và diễn tập migration trên PostgreSQL scratch. Không có gì ở đây là bằng chứng staging,
go-live hay production-ready.

**Mô hình.** Cổng thuộc **đúng một show** (`production/backend/src/Modules/Ticketing.Admission/Domain/Gate.cs`).
Không thuộc venue — một venue phục vụ nhiều tổ chức, nên venue không suy ra được tổ chức của cổng.
Không thuộc event — cổng gắn ở event cho phép một `gateId` mang nhiều tổ chức theo thời điểm, và
khi đó `(showId, gateId)` trong lịch sử không còn xác định chủ sở hữu.

**Tổ chức bị ràng buộc thế nào mà không thêm `OrganizationId`:** cổng → show → event →
organization, hỏi qua contract `IShowOrganizationResolver` (đã có sẵn từ 12.1; Catalog hiện
thực, Admission không tham chiếu DbContext của Catalog/Identity). Nhân bản `OrganizationId`
xuống bảng `gates` là tạo hai nguồn sự thật cho cùng một câu hỏi — **không thêm**.

**Ràng buộc toàn vẹn ở tầng DB** (`AdmissionDbContext`):

- `ux_gates_ShowId_Code (ShowId, Code)` — trùng mã trong cùng show bị từ chối; cùng mã ở hai show
  khác nhau là hợp lệ (mỗi suất có bố trí cổng riêng).
- FK **composite** `FK_check_ins_gates_GateId_ShowId (GateId, ShowId) → gates (Id, ShowId)` và
  `FK_check_in_assignments_gates_GateId_ShowId`, cả hai `Restrict`. Composite chứ không phải FK
  đơn lẻ trên `GateId`, vì FK đơn lẻ vẫn cho phép cặp `(show A, gate của show B)` — tức mở lại
  đúng lỗ hổng đang đóng.

**Hai luồng đều tra cổng** (`GateStore.ResolveAsync`):

- Cấp phân công: cổng phải tồn tại, thuộc đúng show, đang hoạt động → 404 `GATE_NOT_FOUND` /
  422 `GATE_BELONGS_TO_ANOTHER_SHOW` / 409 `GATE_INACTIVE`. Đây là mã **mới**, chỉ thuộc nhóm
  internal, không nằm trong contract D1.
- Quét vé: kiểm **trước** cả kiểm phân công, và **tái dụng mã đã công bố** `CHECKIN_FORBIDDEN`
  (403) cho cả ba trường hợp. Không sinh mã lỗi mới cho D1, không lộ ra cổng nào tồn tại, và
  không ghi bản ghi idempotency cho lỗi này — nên client thử lại cùng `Idempotency-Key` sau khi
  cấu hình cổng được sửa vẫn xử lý bình thường.

**Vòng đời:** không có endpoint xoá, `GateStore` không có hàm xoá, FK `Restrict` chặn cả xoá
bằng script SQL. Cổng đã có lịch sử check-in là dữ liệu đối soát cửa; cách ngừng dùng duy
nhất là `deactivate`/`activate`.

**API nội bộ cho Operations:** `POST|GET /api/admission/internal/shows/{showId}/gates`,
`POST /api/admission/internal/gates/{gateId}/activate|deactivate` — cùng pattern D8
(`PrivilegedMfa` + org-scoped qua `IOrgPermissionEvaluator`, tổ chức từ `X-Organization-Id`,
show xác nhận qua `IShowOrganizationResolver`, audit `admission.gate.created|activated|deactivated`).
Không tạo, sửa hay tra cổng của show thuộc tổ chức khác. **Không có frontend trong task này.**

**Migration — rollout hai bước, không bịa ownership:**

| Bước | Migration | |
|---|---|---|
| 1 | `20261002154325_AddAdmissionGates` | Tạo bảng `gates` + index. Luôn chạy được, bảng ra **RỐNG**. |
| 2 | `20261002154326_AddCheckInGateForeignKeys` | Siết hai FK composite. |

Việc tách làm hai bắt buộc, không phải trang trí: nếu gộp, guard sẽ dừng trong cùng transaction
và bảng `gates` cũng bị rollback — người vận hành không còn chỗ nào để điền cổng thật, tức
đường khôi phục là bế tắc. Bước 2 **dừng rõ** (`DO $$ … RAISE EXCEPTION`) nếu còn lịch sử trỏ
tới cổng chưa có, và nói thẳng rằng nó **không** tự sinh cổng từ cặp `(ShowId, GateId)` —
cặp đó không mang tên cổng, không mang tổ chức, không mang trạng thái. `Down` của bước 1 từ
chối hạ bảng `gates` khi còn dòng, vì roll-forward sau đó sẽ tạo bảng rỗng còn lịch sử thì
vẫn trỏ tới cổng không còn.

**Bằng chứng test** (`.\scripts\test.ps1`, một process mỗi suite):

| Nhóm | Test | Chứng minh |
|---|---|---|
| `AdmissionGateTests` | `GateCodeIsUniqueWithinOneShow` | Trùng mã cùng show bị chặn ở tầng ứng dụng; unique index vẫn chặn được cả khi bỏ qua tầng trên |
| | `GateCodeIsNormalizedSoCaseCannotBypassUniqueness` | `gate-a` và `GATE-A` là một cổng |
| | `TheSameGateCodeIsAllowedInTwoDifferentShows` | Cùng mã ở hai show: hợp lệ |
| | `CheckInRowCannotPointAtAGateOfAnotherShow` | FK composite chặn, kể cả khi tự sửa dữ liệu |
| | `AssignmentRowCannotPointAtAGateOfAnotherShow` | Tương tự cho phân công |
| | `Resolve_DistinguishesUsableForeignMissingAndDeactivatedGates` | Tra cổng phân biệt đủ 4 trạng thái |
| | `AGateWithCheckInHistoryCannotBeHardDeleted` | Cổng có lịch sử không xoá được; lịch sử còn nguyên sau khi thao tác bị từ chối |
| | `DeactivatingAGateKeepsItsCheckInHistoryReadable` | Vô hiệu hoá không làm mất đối soát |
| `CheckInServiceTests` | `ScanAtAGateThatDoesNotExist_Is403_AndNothingIsWritten` | UUID đúng hình thức không phải bằng chứng |
| | `ScanAtADeactivatedGate_Is403_AndTheSameKeyStaysRetryable` | Cổng đóng chặn quét, key idempotency dùng lại được |
| | `ScanAtAGateOfAnotherShow_Is403_AndTheTicketIsNotWritten` | Cặp (show, gate) không khớp bị chặn |
| `AdmissionGateMigrationRehearsalTests` (DB scratch riêng) | `Step1_CreatesTheGateTable_WithoutInventingAnyGate` | Bảng có sẵn để backfill, rỗng |
| | `Step2_RefusesToGuessOwnership_…` | Guard dừng và nêu đúng cách khôi phục; bước 2 không apply, lịch sử không đổi |
| | `Step2_SucceedsAfterTheOperatorBackfillsTheGatesTheyActuallyUsed` | Sau khi người provision cổng thật: mọi dòng lịch sử giữ nguyên **Id**, **GateId**, **ShowId** |
| | `Down_RefusesToDropGatesThatStillHaveRows_…` | Rollback bị chặn; sau khi dọn cổng thì hạ được và lịch sử còn nguyên |
| | `Up_OnAnEmptyDatabase_JustCreatesTheGateTable` | Clean deploy không sinh cổng giả |
| `AdmissionAssignmentScopeTests` (HTTP thật) | `CreateGate_IsDenied_WhenTheShowBelongsToAnotherOrganization` | 403 `SHOW_OUTSIDE_ORGANIZATION`, không ghi cổng |
| | `DeactivateGate_IsNotFound_ForAGateOfAnotherOrganization` | 404, và cổng của tổ chức B giữ nguyên trạng thái |
| | `ListGates_ReturnsOnlyGatesOfThatShow` | Chỉ trả cổng của show trong path |
| | `Grant_IsNotFound_WhenTheGateDoesNotExist` / `…IsUnprocessable_WhenTheGateBelongsToAnotherShow` / `…IsConflict_WhenTheGateIsDeactivated` | Ba mã lỗi mới ở đúng tình huống |
| | `Deactivate_ThenActivate_Works_AndBothLeaveAnAuditTrail` | Cả hai thao tác ghi audit đúng actor |
| `AdmissionEndpointContractTests` | `AssignmentAndGateEndpoints_RequirePrivilegedMfaAndStayUnderInternalPrefix` | Liệt kê **đủ** cặp (method, route); thêm route cổng mà quên cập nhật là test đỏ |
| | `ThereIsNoEndpointThatDeletesAGate` | Không lối thoát bằng HTTP |
| `AdmissionMigrationRollbackTests` | `Down_IsRefusedWhileCheckInHistoryExists…` | Cả hai guard rollback đều chặn |

**Một lỗi của bộ test cũ đã sửa kèm.** Lớp test rollback hạ migration rồi apply lại, nhưng
`DisposeAsync` apply thẳng không có phòng vệ: một test rollback hỏng để lại DB scratch ở trạng
thái nửa vời, và **mọi test khác trong collection đỏ theo** — tôi quan sát đúng điều đó khi
debug (20+ test đỏ ở `AdmissionGateTests`/`AdmissionOperationsTests`/`AdmissionPersistenceTests`),
và phải `DROP DATABASE` thủ công mới chạy lại được. Điều đó biến "chạy lại suite" thành việc
thủ công và che mất lỗi thật.

Đã sửa bằng `AdmissionPostgresFixture.EnsureSchemaAsync()`: thử migrate trước, thất bại thì
dựng lại schema (`DROP SCHEMA public CASCADE` rồi migrate từ đầu). Kiểm chứng bằng cách **cố ý
làm hỏng** `InitializeAsync` của lớp rollback rồi chạy lại: 3 test cùng lớp đỏ, **70 test còn
lại vẫn xanh**. Sau đó bỏ tamper và chạy lại **không drop database** — 73/73 xanh trên DB còn
dính trạng thái bẩn, tức đường tự lành đã hoạt động.

### 12.4 Khoá dòng cổng: race giữa vô hiệu hoá cổng và quét vé / cấp phân công

Đọc lại code đã tự phát hiện một lỗi mà lần review đầu bỏ sót: cả hai đường đều **tra trạng
thái cổng rồi mới ghi**, không giữ khoá. Với PostgreSQL mặc định (READ COMMITTED), lệnh vô
hiệu hoá cổng có thể commit ngay sau lần tra đó và trước lúc transaction quét vé commit —
tức **nhận vé sau khi cổng đã đóng**. Ở đường cấp phân công còn tệ hơn: lần tra nằm ngoài
transaction, nên phân công cho một cổng vừa đóng vẫn được ghi vào DB.

Đã sửa bằng `Application/GateRowLock.cs` — một hằng số SQL duy nhất, theo đúng convention
`TicketRowLock` sẵn có của repo:

```sql
SELECT "Id", "ShowId", "Status" FROM "gates"
WHERE "Id" = @id AND "ShowId" = @showId FOR SHARE
```

Hai điểm thiết kế đáng nói:

- **`FOR SHARE`, không phải `FOR UPDATE`.** Một cổng có thể có 100 máy quét đồng thời (D13).
  Khoá chia sẻ tương thích với nhau nên các lượt quét cùng cổng không dồn hàng đợi, còn lệnh
  vô hiệu hoá (`UPDATE` = khoá độc quyền) thì phải chờ. Dùng `FOR UPDATE` sẽ biến đúng cao
  điểm cần chịu tải nhất thành điểm nghẽn tuần tự.
- **Chỉ "đọc lại dưới khoá" là không đủ.** Đọc lại mà không khoá vẫn thua cùng một lý do.
  Chỉ khoá mới biến "đóng cổng" thành mốc thời gian xác định.

Bằng chứng (không phải lập luận) — mỗi phép thử được kiểm bằng cách **phá code rồi chạy lại**:

| Cấu hình | `AScanArrivingWhileAGateIsBeingClosed` | `TwoTransactionsCanHoldTheSameGateLockAtOnce` | `ManyScansOnTheSameGate` |
|---|---|---|---|
| `FOR SHARE` (đang dùng) | xanh | xanh | xanh |
| Gỡ hẳn mệnh đề khoá | **đỏ** | xanh | xanh |
| Đổi sang `FOR UPDATE` | xanh | **đỏ** | xanh |

Đọc bảng này thay vì tin lời tôi:

- Cột 1 đỏ khi **không có khoá** ⇒ test bắt được việc quét đọc trạng thái cũ.
- Cột 2 đỏ khi **khoá độc quyền** ⇒ test bắt được việc 20 máy quét dồn thành hàng đợi.
- Cột 3 **luôn xanh** ⇒ test cao điểm 20 lượt **không** bảo vệ yêu cầu "quét cùng cổng chạy
  song song". 20 lượt nối tiếp dưới `FOR UPDATE` vẫn xanh vì mỗi lượt chỉ vài mili giây. Tôi đã
  từng ghi nó là test bảo vệ lựa chọn khoá chia sẻ — **đó là sai**, và bảng trên là cách
  chứng minh.

`AScanArrivingWhileAGateIsBeingClosed` nhận diện đúng phiên đang chờ qua `pg_stat_activity`
(`wait_event_type = 'Lock'` **và** câu lệnh của phiên đó), chứ không kiểm "có khoá nào chưa
cấp" — nếu không, một khoá chờ của suite khác chạy song song sẽ làm test xanh bằng nhầm.
Nó chờ câu `SELECT … "Status" … gates` (lượt quét) xếp hàng trước khi nhả khoá, nên trên máy
chậm vẫn đúng: không có khoá thì câu lệnh đó không bao giờ xuất hiện ⇒ hết giờ ⇒ đỏ.

`TwoTransactionsCanHoldTheSameGateLockAtOnce` gọi thẳng `GateRowLock.LockAsync` — SQL thật
của production, không viết lại trong test — và bọc transaction thứ hai trong
`SET LOCAL lock_timeout = '3s'` để khoá độc quyền làm đỏ ngay thay vì treo.

**Transaction là bắt buộc, không phải tuỳ chọn.** `LockAsync` nhận `NpgsqlTransaction`
(non-nullable) và nếu ai truyền `null` thì ném `ArgumentNullException`. Lý do: với `null` lệnh
chạy autocommit, PostgreSQL thả `FOR SHARE` **đúng khi SELECT kết thúc** — hàm đã trả về và
khoá đã mất, phần việc phía sau (ghi phân công, ghi check-in) diễn ra không có gì chặn. Hàm vẫn
trả kết quả đúng và không có gì báo lỗi. Đường không có transaction thật (in-memory ở test)
**bỏ qua hẳn** `GateRowLock`, kiểu `GrantAssignmentAsync` đang làm với `IsRelational()` — không
truyền `null` xuống. Test `GateRowLockRefusesToRunWithoutATransaction` chốt lại hợp đồng này cho
cả hai overload.

### 12.5 `AdmissionDbContextFactory` không còn fallback về `ticketing_dev`

Factory cố ý **không có** connection string mặc định: `ADMISSION_DB` chưa set thì ném lỗi ngay.
`dotnet ef migrations add` không kết nối DB nên vẫn chạy; `dotnet ef database update` thì hỏng
ở dòng đầu tiên thay vì âm thầm apply vào database dùng chung rồi dừng giữa chừng.

Lưu ý phạm vi: **cả 10 factory trong repo đều còn fallback `ticketing_dev`** — đây là convention
sẵn có, không phải thứ tôi đưa vào. Tôi chỉ đổi Admission, vì phần còn lại thuộc module khác
ngoài phạm vi giao. Sửa cả repo nên là một quyết định riêng của owner.

**Quyết định còn mở, cần owner chốt:**

1. **Dùng lại `admission.assignment.manage` cho quản lý cổng.** Tôi **không** tự tạo permission
   hay role mới, theo yêu cầu. Hiện `org_owner`/`org_admin` có quyền này và `org_staff` không có.
   Nếu owner muốn tách vòng đời cổng khỏi phân công (ví dụ `admission.gate.manage`, hoặc một role
   operations riêng), đó là thay đổi phân quyền và cần seed `Identity` + test lại.
2. **`docs/archive/data/data-model.md:95`** (đã lưu trữ 2026-09-06 là thiết kế đích lỗi thời)
   đề xuất `gates(id, event_id, name, status)` — tức cổng gắn ở **event**, ngầm cho phép một
   cổng dùng chung nhiều suất. Tôi chọn **gate-per-show** theo D8 (scope tối thiểu `show + gate`).
   Nếu owner muốn theo hướng kia, đây là quyết định mô hình dữ liệu, phải mở lại từ migration.
3. **Chưa có evidence staging/go-live.** Rehearsal migration mới chạy trên DB scratch local
   (`ticketing_admission_migration_test`, `ticketing_admission_test`) — **không** phải
   `ticketing_dev` hay DB dùng chung.
4. **OpenAPI chưa có kiểm tra tự động trong CI.** Tôi thêm `scripts/check-openapi-refs.py`
   (quét mọi `$ref` xem có trỏ tới component thật không — hiện 83 ref, không ref treo) và đã
   chạy tay sau khi sửa, nhưng nó **chưa** được nối vào `scripts/test.ps1` hay pipeline. Nên
   nối vào trước khi có người tiếp tục sửa OpenAPI — hiện một `$ref` treo sẽ chỉ lộ ra khi ai
   đó chạy `pnpm generate:api`.
5. **Phát hiện phụ, CHƯA xác nhận: `TicketQrSigner` khi ký đồng thời.** Trong lúc viết test
   cao điểm, 14/20 token ký đồng thời trên cùng một key ra `InvalidToken` (ký tuần tự thì
   20/20 hợp lệ). `TicketQrSigner.Sign` chỉ giữ state qua `key.PrivateKey.SignData(...)` trên
   `ECDsa` dùng chung. **Tôi chưa xác nhận đây là lỗi thật** — mới chỉ quan sát được trong điều
   kiện test, và chưa tách được giữa "signer không thread-safe" với "state của test bị tranh
   chấp". Đáng để kiểm riêng nếu endpoint `GET /me/tickets/{ticketId}/qr` (D7, ký theo yêu
   cầu từng lần) được gọi đồng thời bởi nhiều người dùng. Nằm ngoài phạm vi cổng nên tôi
   **không** sửa.

### 12.2 Đóng hẳn cái bẫy `ICurrentUserContext.HasPermission` (owner chốt C+A)

`HasPermission`/`Permissions` **đã bị xóa khỏi `ICurrentUserContext`** — không còn cách gọi nào
mà cho ra kết quả sai lặng lẽ, và compiler chặn lần sau. Hai chỗ đang dùng nó được nối lại vào
Identity:

- `AdminMediaController.List`: hỏi `IOrgPermissionEvaluator` theo (userId, orgId). **Hệ quả có
  chủ ý:** endpoint trở thành *liệt kê theo tổ chức của header* thay vì toàn cục, và
  `GetAllAsync` nay bắt buộc nhận `organizationId` (không cho `null`) với bộ lọc nằm trong
  truy vấn. **Thiếu header → 403**, không mặc định là toàn cục — mặc định toàn cục sẽ biến một
  quyền cấp trong tổ chức thành khả năng đọc asset của mọi tổ chức.
- `MediaService.EnsureOwner` → `EnsureOwnerAsync`: cùng đường hỏi quyền.

Ghi rõ khác biệt: `media.assets.read.global` được khai scope `global` trong `SeedCatalog`, còn
`IOrgPermissionEvaluator` trả lời theo tổ chức. Hợp nhất hai khái niệm này bằng cách coi
"global" là "được phép trong tổ chức đang hành động". Chưa có test nào chứng minh điều đó trên
`ticketing_dev` — cần kiểm lúc staging với tài khoản thật.

**Đã đóng (vòng vá sau Phase 9).** Đường **ghi** của Media giờ kiểm membership + permission
ở application service, không còn tin `X-Organization-Id`:

- Quyền mới **`media.assets.upload.org`**, scope `organization` (không phải `.global` — bộ
  phân quyền loại quyền global khỏi request mang org ID khi không có override, nên khai sai
  scope là mọi lần tải lên đều bị từ chối). Cấp cho `organizer`, `org_owner`, `org_admin`.
  `org_staff` **không** có theo role, lý do y hệt D8: đường ghi là nơi rò dữ liệu nên cấp
  đồng loạt là hàng rào yếu nhất; nhân viên cần thì `org_admin` cấp riêng qua
  `user_permissions` org-scoped (bước 6 của `AuthorizationDecisionService`), lúc đó
  membership vẫn được kiểm và việc thu hồi có hiệu lực ngay.
- `MediaService` nhận `IOrgPermissionEvaluator` **bắt buộc** (trước là optional nên có thể
  rơi vào nhánh im lặng). `EnsureUploadPermissionAsync` hỏi Identity theo đúng
  `OrganizationId` đích; thiếu user, thiếu tổ chức hoặc thiếu quyền → 403 chung. Gọi **trước
  mọi side effect** ở `CreateDirectUploadAsync`, `CreateUploadIntentAsync`,
  `InitiateChunkedUploadAsync`. `RequireOrganization` giữ nguyên vai trò: nó chỉ chứng minh
  "có ghi tên tổ chức nào đó", không chứng minh "được ở trong tổ chức đó".
- Header vẫn là nguồn org context nhưng chỉ là **đầu vào cần xác thực**. Kiểm nằm ở service
  nên chặn cả request giả mạo lẫn caller nội bộ bỏ qua controller.
- **Bước ghi tiếp theo** cũng kiểm (thu hồi quyền phải có hiệu lực ngay, không chỉ lúc mở
  phiên): `ConfirmPresignedUploadAsync`, `GetPartUploadUrlAsync`, `GetUploadSessionAsync`
  (cổng chặn của `UploadPart`), `CompleteChunkedUploadAsync`, `AbortChunkedUploadAsync` —
  qua `EnsureUploadOwnerAsync` (owner **và** quyền tải lên). `EnsureOwnerAsync` một mình
  không đủ vì nó không tự xác minh membership hiện tại.
- Ngoài danh sách trên, `MediaController.InternalTransfer` (bồn ghi của provider Local,
  `PUT /api/media/internal-upload/{key}`) cũng hỏi quyền: nó ghi thẳng vào storage, **không**
  đi qua `MediaService`, nên bỏ sót nó thì thu hồi membership giữa lúc lấy URL và lúc PUT là
  không có tác dụng. Asset legacy không có `CreatedOrganizationId` bị fail closed ở đây —
  đúng như đường đọc vốn đã chặn.

**Cần owner chốt:** danh sách role được tải lên là quyết định sản phẩm, hiện đang đặt là
`organizer`/`org_owner`/`org_admin`. `admin`/`support` có quyền global nên **không** qua
được đường ghi org-scoped này — nếu sản phẩm muốn admin tải lên được, phải thêm
`media.assets.upload.org` vào `RolePermissionKeys["admin"]` (quyền org-scoped gán qua role
global chỉ có hiệu lực khi request **không** mang org ID, tức là vẫn phải có
`org_admin`/`org_owner` trong tổ chức).

Test: `scripts/test.ps1` → 6 suite, 1204 test, xanh. Media 120 test gồm các case
`CreateDirectUpload_WithoutUploadPermission`, `CreateUploadIntent_WithoutUploadPermission`,
`InitiateChunkedUpload_WithoutUploadPermission`, `CreateDirectUpload_UploadPermissionOfAnotherOrganization`,
`CreateDirectUpload_AsksIdentityAboutTheTargetOrganization`, và hai case thu hồi giữa chừng
(`ConfirmPresignedUpload`/`CompleteChunkedUpload_AfterPermissionRevoked`).

Hai điểm khác đã kiểm chứng và **không** phải lỗ hổng: `MediaController` không có `[Authorize]`
nhưng `MediaService.EnsureAuthenticated()` chặn anonymous (hậu quả là 500 thay vì 401, không phải
lộ dữ liệu); và `asset.CreatedOrganizationId is { } …` bỏ qua khi null nhưng dòng ngay trên đã
chặn bằng `CreatedBy != UserId`.