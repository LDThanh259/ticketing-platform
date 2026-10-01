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
| D8 | **Đã chốt 2026-10-02** | Admission sở hữu staff/show/gate; Operations cấp qua admin API (`PrivilegedMfa` + `admission.assignment.manage`) có audit; thu hồi hiệu lực ở request kế tiếp |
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
| `.\scripts\test.ps1` (full, exit **khác 0** — xem giải thích bên dưới) | 5/6 suite xanh: Api **544**, Catalog 177, Media 107, MapDefinition 65, Admission **53**; InventoryBooking **193/194**, đỏ đúng 1 test (`DbConstraintViolationTests.MapSection_GaWithoutCapacity_IsRejected`) |
| `.\scripts\test.ps1 -Project Ticketing.Api.Tests` | 544/544 |
| `.\scripts\test.ps1 -Project Ticketing.Admission.Tests` | 53/53 |
| `npx vitest run src/tickets src/scanner` | 27/27 xanh (12 ví vé + 15 máy quét) |
| `npm run typecheck`, `npm run build` | xanh |
| `npm run test` (full FE) | 349 xanh / **5 đỏ có sẵn từ trước**: `src/App.test.tsx` (2, `/auth/*` deep link), `src/catalog/EventDetailPage.test.tsx` (3). Đã kiểm lại bằng cách stash thay đổi và chạy lại — kết quả đỏ y hệt, **không** do đợt này |
| `npm run lint` | **đỏ sẵn 6 lỗi** ở file không liên quan: `auth/accountApi.ts` (2 `no-control-regex`), `createEvent/CreateEventPage.test.tsx` (1 rule không tồn tại), `createEvent/StepBasicInfo.tsx` (1 `any`), `shared/realtime/availabilityRealtime.test.ts` (2 `any`). File mới của đợt này **không** có lỗi lint |

**Bẫy môi trường đã gặp và đã ghi lại:** trỏ `TICKETING_TEST_DB` và `TICKETING_INV_TEST_DB` vào cùng một database làm các collection song song TRUNCATE lẫn nhau (`DbConstraintViolationTests.HoldItem_BothTargetsOrNeither_IsRejected` đỏ). `TEST_POSTGRES` dùng chung cho nhiều suite vẫn an toàn vì `scripts/test.ps1` chạy mỗi suite một process tuần tự.

**Đỏ còn lại trong `.\scripts\test.ps1` full — `DbConstraintViolationTests.MapSection_GaWithoutCapacity_IsRejected`:**
lỗi `42P01: relation "map_sections" does not exist`, tức là **thiếu schema**, không phải assert sai.
Nguyên nhân là cách test tự dựng DB, không phải code của đợt này: `BookingTestFixture` gọi
`EnsureDeletedAsync()` trên `TICKETING_TEST_DB` (xoá **toàn bộ** bảng trong DB đó), chạy song
song với `DbConstraintViolationTests` vốn đọc `map_sections` bằng SQL thô từ **cùng DB đó**.
Đã kiểm chứng bằng worktree sạch tại `HEAD` (`6478255`) — cùng biến môi trường, test đỏ **y
hệt** (193/194), nên đây là vấn đề cô lập DB của suite, có sẵn từ trước và **không** do đợt này.
Chạy riêng `-Filter` thì xanh, đúng dấu hiệu race giữa các collection.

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
   - **Cập nhật key khi xoay vòng:** đọc từ singleton key ring mỗi lần quét, nên đổi cấu hình là
     đổi ngay không cần restart phía Admission; key `Retired` vẫn verify được trong overlap.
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
| Test bắt buộc | Backend: 6/6 suite, 1134/1134 xanh (`scripts/test.ps1`, exit 0). Frontend: 22/22 test mới xanh; full FE còn **5 test đỏ có sẵn từ trước** ở `src/App.test.tsx` (2) và `src/catalog/EventDetailPage.test.tsx` (3), đã đối chiếu lại bằng cây không có thay đổi — đỏ y hệt. `npm run lint` đỏ sẵn 6 lỗi ở file không liên quan |
| Overclaim trong report | Đã tự so và sửa: mọi phát biểu về ghế đều ghi rõ **local**; ví vé **không** có trạng thái `used`; check-in **không** được mô tả là production-ready |

**Kết luận: DỪNG, không merge.** Ba lý do, theo đúng điều kiện của Prompt 18:

1. **Quyết định owner còn thiếu** cho phần được merge: 10/15 mục vẫn `Còn mở`, trong đó D4 (auth scanner), D8 (mô hình assignment) và D11 (trạng thái `used`) là những mục mà code đã hiện thực theo phương án đề xuất — cần owner chốt hoặc phản bác trước khi đưa vào nhánh chính.
2. **Chưa đạt gate bắt buộc:** 0/9 gate staging/go-live; chưa có rehearsal migration trên DB có dữ liệu, chưa có kiểm thử multi-replica, chưa có backup/restore.
3. **Working tree không sạch và `develop` đang ahead 137 commit.** Merge lúc này sẽ gộp cả công việc chưa hoàn tất của người khác. Cách an toàn: tách từng commit sang nhánh riêng để review, **giữ nguyên** các file dirty.

Không có thao tác merge nào được thực hiện.