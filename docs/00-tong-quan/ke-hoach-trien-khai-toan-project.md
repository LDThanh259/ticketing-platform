# Kế hoạch triển khai production toàn project

Ngày lập: 2026-09-06  
Phạm vi: chỉ mã nguồn trong `production/`  
Mốc lập kế hoạch: hoàn tất triển khai MEDIA-007 và MEDIA-008 tại commit `8a44a9440188228aaf817451e792a72d62f34f52` trên nhánh `media-007-008`. Đây là mốc đầu vào, không giới hạn phạm vi kế hoạch vào Media.

## Nguyên tắc điều hành

- MEDIA-007 và MEDIA-008 chỉ được chuyển sang “hoàn thành” sau khi có bằng chứng độc lập: build, test bảo mật, test tích hợp storage Local/MinIO và kiểm tra path traversal/symlink/signed URL.
- `develop` là branch chính để tích hợp task. Trước mỗi task phải chuyển về `develop`, pull thay đổi mới nhất rồi mới tạo branch task từ đó; không tạo branch từ `main`, branch task khác hoặc working tree chưa đồng bộ.
- Mỗi task làm trên một branch riêng theo quy ước `<task-id>-<short-name>`, không thêm tiền tố `codex/`. Không trộn thay đổi Map Editor chưa nghiệm thu vào các task Media.
- Trước khi tạo branch phải kiểm tra working tree và commit base; nếu có thay đổi chưa commit thì dừng và báo rõ, không tự ý stash, reset hoặc bỏ thay đổi của người khác.
- Một task chỉ được đóng khi acceptance pass, migration đã review SQL, log/metrics cần thiết đã có và tài liệu task ghi commit/bằng chứng.
- Không cập nhật trạng thái SSOT thành production-ready chỉ dựa trên báo cáo do cùng commit tạo ra.

## Quy trình tìm tài liệu cho từng task

Tra cứu theo thứ tự sau để giảm bỏ sót và tránh dùng nhầm tài liệu cũ:

1. Tìm đúng task ID trong `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` và `docs/00-tong-quan/goi-viec.md` bằng `rg -n "TASK-ID" docs`.
2. Mở đủ ba tài liệu của module: `docs/module-<module>/01-nghiep-vu.md`, `02-ky-thuat.md`, `03-trien-khai.md`. Đọc mục cùng task ID, dependency, error code, migration, acceptance và rollback.
3. Từ các liên kết source trong mục task, kiểm tra trực tiếp `production/`; dùng `rg -n "Class|Method|Route|ErrorCode" production/<module>` để tìm caller/callee và mọi implementation thay vì chỉ đọc file được dẫn.
4. Đối chiếu schema tại `docs/00-tong-quan/schema-du-lieu-production.md` và model snapshot/migration hiện tại trước khi đổi database.
5. Tìm ADR, security, testing và NFR được task liên kết. Nếu tài liệu mâu thuẫn, ưu tiên contract task + mã nguồn `production/` hiện tại, ghi lại mâu thuẫn trong báo cáo.
6. Không dùng `docs/archive/` làm đặc tả triển khai. Chỉ dùng file archive để truy vết quyết định và phải ghi rõ đó là nguồn lịch sử.
7. Ghi commit base, ngày đọc tài liệu và các file nguồn đã kiểm tra vào báo cáo task để lần sau có thể tái lập việc tra cứu.

### Bộ file tối thiểu phải cung cấp cho agent

Mỗi prompt phải nêu task ID, đường dẫn ba tài liệu module, báo cáo tổng hợp, schema nếu có database, ADR/security/testing liên quan và danh sách thư mục `production/` cần kiểm tra. Không gửi toàn bộ repository nếu task chỉ thuộc một module; agent vẫn phải tìm caller/callee cross-module trước khi sửa.

## Thứ tự bắt buộc theo luồng nghiệp vụ

MEDIA-007/008 là mốc kiểm chứng hiện tại. Các phase sau được sắp theo luồng bán vé và dependency; mỗi dòng có thể chứa nhiều work package.

| Thứ tự | Luồng/nhóm | Task chính | Phụ thuộc | Cổng hoàn thành |
|---:|---|---|---|---|
| 0 | Cổng Media hiện tại | MEDIA-007, MEDIA-008 | `production/` Media và tài liệu module | Security + integration Local/MinIO pass |
| 1 | ✅ Nền tảng giao dịch | NEN_TANG-001..010, VAN_HANH-002 | Không | Đã xong: transaction, outbox, error, CSRF/session và boot DB pass |
| 2 | Danh tính và quyền | IDENTITY-001..042; [WP-IDENTITY-MIG](goi-viec.md#wp-identity-mig) chỉ chạy khi ADR migration được duyệt | Phase 1 | Implementation/local regression đã đi xa nhưng **chưa đóng go-live**: `IDENTITY-MIG-014` còn gated PostgreSQL/2 replica/protocol E2E; `IDENTITY-MIG-015` PARTIAL; `IDENTITY-MIG-016` chưa được chứng minh |
| 3 | Nội dung Media bổ trợ | MEDIA-001..006, MEDIA-009..014, MEDIA-016 | Phase 0–2 | Local/compose integration đã có evidence cho nhiều luồng, nhưng **chưa hoàn tất Phase 3**: các report MEDIA còn PARTIAL nếu thiếu staging/MinIO/PostgreSQL parity, cleanup vật lý, cross-user/expired URL và DataProtection key ring |
| 4 | ✅ Catalog và publish | CATALOG-001..020 | Phase 1–3 | Đã hoàn tất implementation và acceptance local: venue/event scope, public DTO, draft/review audit, approve/reject outbox, publish/outbox atomic, worker lifecycle; staging smoke/rollback drill còn thuộc cổng go-live |
| 5 | Cấu hình sơ đồ chỗ | MAPDEFINITION-001..004 | Phase 2 + Catalog | Map read/write scope; published map immutable; migration/rollback pass |
| 6 | Tồn kho và provisioning | INVENTORY-001..012 | Phase 1, 4, 5 | Seat/GA provisioning, mark sold, retry/quarantine và concurrency pass |
| 7 | Giữ chỗ và đơn hàng | BOOKING-001..008 | Phase 6 | Hold, idempotency, expiry, public API, order/checkout và pricing snapshot pass |
| 8 | Thanh toán | PAYMENT-001..005 | Phase 7 | Create payment, IPN verify, late payment/refund/reconciliation pass |
| 9 | Phát hành và kiểm vé | TICKETING-001..003, ADMISSION-001..003 | Phase 7–8; owner decisions trong report readiness; OpenAPI base-path prerequisite | Paid → ticket → QR → atomic online check-in; chưa đóng, chưa có staging/rollback gate |
| 10 | Transcode và thông báo | MEDIA-015, MEDIA-017; NOTIFICATION-001..028 | Phase 1–4, 8–9 theo event | Worker retry/DLQ, template, email/push và không gửi trùng pass |
| 11 | Frontend theo journey | FRONTEND-001..026; đề xuất thêm FRONTEND-027..029 cho ticket wallet/QR, staff scanner và gate stats | API của phase 2–10, TICKETING-002/ADMISSION và auth contract; xem report readiness | E2E khám phá → mua → thanh toán → nhận vé → check-in; FE phụ thuộc chưa được đưa lên trước API |
| 12 | Go-live và vận hành | VAN_HANH-001, 003..006; NFR/security regression | Tất cả phase trước | Staging smoke, backup/restore, rollback drill và monitoring pass |

P2 chỉ được triển khai sau khi các P0/P1 blocking của cùng luồng đã pass. Danh sách đầy đủ 184 work package và trạng thái từng ID vẫn nằm ở [goi-viec.md](goi-viec.md) và các tài liệu module; bảng trên là thứ tự điều phối, không thay thế danh sách đó.

### Phase 8 — PAYMENT-001..005 (đóng tạm implementation/local evidence, 2026-09-16)

PaymentDbContext, schema migration, create-attempt, VNPAY signature/IPN, late-success exception và expiry worker đã được triển khai trên branch task. Đây không phải production-ready; provider sandbox/refund/reconciliation chuyển sang Phase 8B/Payment provider migration. Còn thiếu staging parity và rollback drill.

### Phase 8B — hardening PayPal (2026-09-17)

PayPal sandbox checkout/capture/verified webhook flow **closed** theo evidence local trước. Production readiness vẫn **gated**: đang hoàn thiện reconciliation và behavior tests, chưa có staging webhook/reconciliation thật, migration/rollback rehearsal và downstream thu hồi vé. `payment.confirmed` đã có consumer thật (TICKETING-001, báo cáo 2026-09-27) và PayPal đã lưu approval URL để buyer tiếp tục được approval; `payment.refunded` vẫn chưa có consumer nên **chưa thu hồi được vé**. Xem [report hardening](../reports/2026-09-17-payment-paypal-hardening.md); không dùng build/test local để đóng go-live.

### Điều chỉnh SSOT 2026-09-10 — Identity/Media chưa được overclaim

Rà lại các report hiện tại cho thấy các dòng Phase 2/3 trước đây dùng chữ "pass" quá rộng. Từ nay chỉ coi một phase là hoàn tất khi report acceptance mới hơn ghi rõ production/staging gate đã đóng; local/unit/compose evidence chỉ là implementation evidence.

- Identity: `2026-09-07-identity-mig-014-dual-provider-regression-gate.md` vẫn để gated PostgreSQL thật, OpenIddict protocol E2E, Data Protection/cert rotation/session cross-replica và canary; `2026-09-07-identity-mig-015-staging-canary-checklist.md` ghi `PARTIAL`; `IDENTITY-MIG-016` phụ thuộc 015 pass + approval vận hành. Không tuyên bố `IDENTITY-MIG-001..016 pass` nếu chưa có report supersede.
- Identity email: forced reset/confirm email vẫn cần consumer cho outbox `identity.email_confirmation_requested` và `identity.password_reset_requested` trước khi chứng minh campaign/cutover thật.
- Identity TTL/keys/MFA: token lifetime cần đối chiếu ADR-011; key rotation/Data Protection và privileged MFA còn smoke staging/two-replica trước go-live.
- Media: `2026-09-09-media-integration-runtime.md` là evidence integration local với MinIO/PostgreSQL compose, không thay thế staging evidence và không đủ để đóng toàn bộ Phase 3.
- Media còn thiếu trước khi đóng Phase 3: physical object cleanup/retention worker, ownership cross-user runtime case, expired presigned URL/TTL case, DataProtection key ring persist/share ngoài container, staging MinIO/PostgreSQL parity cho direct/presigned/chunked/admin/cleanup.
- Các report `2026-09-09-MEDIA-001..016*.md` đang ghi `PARTIAL` vẫn là trạng thái có hiệu lực cho đến khi có report supersede dẫn evidence mới.

## Chi tiết cổng MEDIA-007/008 — trạng thái 2026-09-06

> Cập nhật 2026-09-06 trên branch `media-007-008-gate` (base: `develop` @ `2b9dc8f`). Trạng thái **code hoàn tất, Local security test pass — chưa đóng go-live**: còn thiếu bằng chứng integration MinIO/PostgreSQL và staging smoke trước khi chuyển mốc này sang “hoàn thành” theo đúng nguyên tắc điều hành ở đầu file.

Agent đã đọc trước: `docs/README.md`, `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md`, ba file `docs/module-media/`, `production/backend/src/Modules/Ticketing.Media/`, và test project Media.

### Kiểm tra tối thiểu — kết quả đối chiếu:

1. ✅ Key tuyệt đối, `..`, encoded traversal, separator khác hệ điều hành và key rỗng đều bị từ chối.
   - `LocalStorageProvider.ResolvePath()` được siết lại: tách kiểm tra rõ ràng (rỗng, dài >1024, absolute, ký tự điều khiển/invalid, từng path component) và bổ sung `ContainsTraversal()` chặn biến thể URL-encoded (`..%2f`, `%2e%2e`, double-encoded `%252e`, overlong UTF-8 `%c0%ae`, backslash).
   - Điểm yếu cũ: ResolvePath chỉ kiểm tra segment literal (`.`/`..`) nên key dạng `%2e%2e%2f…`, `%252e%252e…`, `..%5c…` lọt qua và gây 403/ghi lệch thay vì 400 — đã được bịt (xem bằng chứng test bên dưới).
2. ✅ Canonical path luôn nằm dưới storage root; kiểm tra symlink/junction không thoát root.
   - `Path.GetFullPath` + `StartsWith(boundary)` với so sánh theo OS (OrdinalIgnoreCase trên Windows); duyệt toàn bộ ancestor để phát hiện `FileAttributes.ReparsePoint`.
3. ✅ Internal upload/download không cho truy cập tùy ý ngoài policy; signed URL có expiry và không chứa secret.
   - Token qua `LocalStorageUrlSigner` (DataProtection, time-limited, purpose = storage key + method + purpose); kiểm tra owner + trạng thái asset (Pending/Ready); response header `Cache-Control: no-store`, `Referrer-Policy: no-referrer`; lỗi chuẩn hóa `application/problem+json` không lộ path.
4. ⏳ Local và MinIO tương đương status lỗi/content-type/stream disposal/retry: **mới xác minh ở Local**. `MinioStorageProvider` ủy quyền phần chunked + resolve path qua `LocalStorageProvider` (nên hưởng chung lớp chặn traversal), nhưng parity end-to-end cần integration test với MinIO thật ở staging.
5. ✅ Test qua controller/service boundary.
   - `LocalStorageSecurityTests` gọi `MediaController.InternalUpload()`/`InternalDownload()` (kể cả qua HTTP routing thật) chứ không chỉ test helper.

### Bằng chứng (chạy 2026-09-06, máy local, .NET SDK 9.0.103):

```text
# Build (node reuse tắt do môi trường sandbox không mở được named pipe của compiler server)
$env:MSBUILDDISABLENODEREUSE='1'
dotnet build production/backend/src/Modules/Ticketing.Media/Ticketing.Media.csproj --no-restore -m:1 -nodeReuse:false
→ Build succeeded. 0 Warning(s) 0 Error(s)

# Toàn bộ test project Media
dotnet test production/tests/Modules/Ticketing.Media.Tests/Ticketing.Media.Tests.csproj --no-build -m:1 -nodeReuse:false
→ Total tests: 69 — Passed: 69, Failed: 0
```

Trong 69 test pass có đủ negative cases: key rỗng, `../`, `a/../../`, `%2e%2e%2f`, `%252e%252e%252f`, `..%5c`, `C:\Windows`, `\\server\share`, `C:relative`, `a//`, `a/./`, `a/.. /`, `a/file:stream`; symlink/junction không thoát root; signed URL sai mục đích/phương thức/hết hạn/giả mạo đều 403; unsigned 401; asset khác owner 403; traversal qua HTTP routing trả 400.

Chi tiết bàn giao (commit, file đổi, test evidence, rủi ro, rollback): [docs/reports/2026-09-06-media-007-008-gate-evidence.md](../reports/2026-09-06-media-007-008-gate-evidence.md).

### Thay đổi production:

- File: `production/backend/src/Modules/Ticketing.Media/Infrastructure/Storage/Local/LocalStorageProvider.cs`
- Thay đổi: bổ sung chặn URL-encoded traversal (`ContainsTraversal`) và tách `ResolvePath()` thành các kiểm tra rõ ràng; hành vi key hợp lệ giữ nguyên (key do server sinh: `{module}/{yyyy}/{MM}/{guid}{ext}`, `.parts/…`).

### Còn lại trước khi đóng gate (phase 0 → phase 1):

- Chạy integration MinIO (status lỗi, content type, stream disposal, retry) và smoke staging cho `internal-upload`/`internal-download`; lưu log/bằng chứng staging vào MEDIA-007/008.
- Xác nhận DataProtection key ring được persist/share giữa các instance (signed URL không đổi sau restart/replica).

## Quy tắc bàn giao mỗi task

Bàn giao gồm: task ID, branch/commit, file production đã đổi, migration/SQL nếu có, test command và kết quả, request/response mẫu, rủi ro còn lại, rollback, và cập nhật trạng thái tài liệu. Nếu chưa có test runtime phù hợp, giữ trạng thái “TRIỂN KHAI DỞ DANG/THIẾU SÓT”.

## Prompt dùng cho agent

```text
Triển khai [TASK-ID] cho ticketing-platform.

Phạm vi bắt buộc:
- Chỉ sửa mã nguồn trong production/; chỉ sửa docs khi cần ghi bằng chứng của task.
- Branch chính là develop. Trước khi làm: `git switch develop` rồi `git pull --ff-only`; kiểm tra working tree sạch và ghi commit base, sau đó tạo branch `[task-id]-[short-name]` từ develop.
- Không dùng main, branch task khác hoặc commit chưa nghiệm thu làm base; không tự ý stash/reset/checkout bỏ thay đổi cục bộ.
- Đọc trước docs/README.md, docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md,
  docs/module-[module]/01-nghiep-vu.md, 02-ky-thuat.md, 03-trien-khai.md
  và các file production được dẫn trong task.
- Không coi báo cáo lịch sử hoặc code chưa test là bằng chứng hoàn thành.
- Không phụ thuộc vào Map Editor commit chưa nghiệm thu.
- Tìm tài liệu bằng task ID trong `docs/00-tong-quan/bao-cao-ra-soat-tong-hop.md` và `goi-viec.md`; đọc đủ ba file module, schema/ADR/security/testing liên quan; không dùng `docs/archive/` làm đặc tả.

Yêu cầu:
1. Nêu commit base từ develop, contract hiện tại, rủi ro và dependency của [TASK-ID].
2. Đối chiếu caller/callee và xác định file production tối thiểu cần sửa.
3. Implement root cause, giữ tương thích contract khi tài liệu yêu cầu.
4. Bổ sung test có ý nghĩa ở boundary; với security phải có negative cases.
5. Chạy build/test/integration phù hợp và lưu lệnh + kết quả.
6. Kiểm tra migration, rollback, logging, quyền và dữ liệu nhạy cảm.
7. Chỉ báo “hoàn thành” khi acceptance pass; nếu chưa, ghi rõ blocker và trạng thái dở dang.
8. Trả báo cáo gồm commit, file đổi, test evidence, rủi ro và đề xuất task kế tiếp.
```

## Tiêu chí đổi thứ tự

Chỉ đổi thứ tự khi có bằng chứng dependency mới từ source hoặc khi một P0/security issue cần chặn go-live. Mọi thay đổi thứ tự phải ghi vào file này cùng ngày, lý do và task bị ảnh hưởng.
