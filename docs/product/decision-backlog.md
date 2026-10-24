# Product decision backlog

**Cập nhật:** 2026-10-24

## Quyết định provider/currency MVP — chỉ thị owner trong đợt remediation

MVP dùng PayPal làm provider mặc định và USD làm currency mặc định cho event mới. VNPAY/VND được hoãn; giữ `Payment:Vnpay:Enabled=false` và không xóa code VNPAY. Quyết định này ghi nhận scope MVP, không phải phê duyệt production go-live.

- Existing event có currency VND chưa được thống kê; cần inventory chỉ đọc rồi owner quyết cách xử lý trước migration dữ liệu. Không đổi VND âm thầm.
- PayPal sandbox E2E chưa chạy trong đợt này do sandbox credentials/environment không được cấu hình ở workspace.

**Người duyệt:** ____________________

**Ngày hiệu lực:** ____________________

## Ưu tiên thực hiện payment — chỉ thị ngày 21/10/2026

Theo yêu cầu trực tiếp của owner trong phiên bàn giao: **ưu tiên xử lý và kiểm thử PayPal vì đã có đủ môi trường sandbox; tạm ngưng tích hợp/acceptance VNPAY cần provider vì chưa có môi trường sandbox**. Đây là thông tin môi trường do owner cung cấp, chưa phải kết quả xác minh kết nối hoặc test pass.

- PayPal: tiếp tục sửa lỗi và test sandbox create/approve/capture, verified webhook, cancel, refund, idempotency và settlement → inventory → ticket. Dùng currency được PayPal hỗ trợ; không tự chuyển VND sang PayPal hoặc thêm FX.
- VNPAY: ghi `DEFERRED — thiếu sandbox`, không tính là đã nghiệm thu. Không dùng live thay sandbox. Có thể tiếp tục chạy static/unit tests hiện có; mở lại tích hợp khi owner cung cấp sandbox và cấu hình cần thiết, sau đó xác minh môi trường trước khi gọi provider.
- Cập nhật 24/10 ở trên chốt provider/currency cho MVP. Chỉ thị 21/10 bên dưới là lịch sử ưu tiên sandbox; không thay thế quyết định mới hoặc điều kiện production go-live.

Áp dụng cho [kế hoạch remediation](../reviews/2026-10-21-remediation-plan.md), [FIX-005/FIX-009](../reviews/2026-10-21-fix-agent-prompts.md) và [VERIFY-05 PayPal sandbox](../reviews/2026-10-21-verification-prompts.md#verify-05--paypal-sandbox-payment-e2e).

## Quyết định đã chốt

| ID | Quyết định | Trạng thái |
|---|---|---|
| PD-002 | Payment provider mặc định MVP là PayPal; VNPAY deferred | Decided |
| PD-003 | Currency mặc định event MVP là USD; VND/VNPAY deferred | Decided |
| PD-004 | MVP hỗ trợ cả GA và reserved seating | Decided |
| PD-005 | Hold TTL là 15 phút theo database time | Decided |
| PD-006 | Late payment success không phát hành vé; chuyển `LateSuccessRefundPending` | Decided |
| PD-007 | Organizer/event review có thể cấu hình Required/Optional | Decided |

## Quyết định còn mở

### PD-001: Guest checkout và xác minh guest

**Trạng thái:** Còn mở. Guest checkout đang tắt trong MVP; Booking API yêu cầu session của account.

- **Câu hỏi:** Nếu mở guest checkout, guest bị tắt mặc định hay bật theo platform/event? Xác minh bằng email, OTP điện thoại hay cả hai? Order được liên kết hoặc chuyển sang account như thế nào?
- **Phương án:** (1) tiếp tục tắt guest; (2) chỉ bật sau xác minh email; (3) bật theo policy với xác minh email/OTP được cấu hình.
- **Đề xuất:** giữ guest tắt cho đến khi owner chọn default, phương thức xác minh và quy tắc liên kết account.
- **Người quyết:** Product/owner, cùng Security/Identity cho phương thức xác minh.

### PD-010: Contract, key và vận hành Admission Phase 9

**Trạng thái:** Đã trình 15 quyết định D1–D15 cho owner ngày 2026-09-30. Kết quả đợt đó: **0/15 mục có giá trị sau `CHỐT:`, 15/15 mục là `[ĐỂ MỞ]`.** Sau đó trong cùng ngày **D12, D9, D10 (tách thành D10a và D10b), D1 và D5 đã được chốt** (xem các mục tương ứng và bảng "Lịch sử chốt"); Ngày **2026-10-02 chốt tiếp D2, D3, D4, D6, D7, D8, D11, D13, D14** và **phần giá trị còn chờ của D5**; **D15 chốt nguyên tắc** (giữ auto-revoke khi refund đã hoàn tất, có xác minh và gắn đúng order; giữ nguyên lịch sử Accepted, thu hồi token cho lần dùng sau, ghi audit/manual-review signal; không dùng feature flag thay cho quyết định nghiệp vụ) với **hai câu hỏi con còn mở**: refund một phần, và refund sau khi vé đã check-in. Mọi dòng "đề xuất" dưới đây là đề xuất kỹ thuật để owner duyệt hoặc phản bác, **không phải quyết định**. Các task trong chuỗi Phase 9/11 còn mở được liệt kê ở cuối mục.

**Quy tắc ghi trạng thái:** một mục chỉ chuyển sang "đã chốt" khi mục đó ghi rõ **giá trị + ngày + nhóm/người chốt** và thêm một dòng vào bảng "Lịch sử chốt". Thiếu bất kỳ thành phần nào thì giữ "còn mở". Mục `[ĐỂ MỞ]` phải có câu hỏi trả lời được, các lựa chọn, tác động từng lựa chọn và task bị chặn.

**Bằng chứng:** [báo cáo readiness Phase 9](../reports/2026-09-30-phase-9-admission-readiness.md) — đối chiếu spec/runtime/code cho từng mục.

**Kết luận readiness đã có căn cứ (giữ nguyên, không mở lại trong PD-010):**

- Check-in Phase 9 là **online-only**. Offline/LAN mesh nằm ở [PD-011](#pd-011-offline-check-in-sau-mvp); offline/LAN sync và QR động không thuộc Phase 9/MVP.
- **FRONTEND-027..029 thuộc Phase 11**, sau khi có API/auth contract; không đẩy UI vào Phase 9.
- `docs/api/openapi.yaml` phải được xác minh mapping với route runtime **trước** khi regenerate `api.generated.ts` (prerequisite `OPENAPI-BASEPATH-001`).
- Không gọi Phase 9 là production-ready khi còn thiếu staging rehearsal, rollback evidence và go-live approval; local test/migration không thay thế các gate đó.

#### PD-010 — bảng trạng thái D1–D15

| ID | Chủ đề | Trạng thái | Cần owner | Task bị chặn |
|---|---|---|---|---|
| D1 | Check-in contract (route/body/idempotency/error) | **Đã chốt 2026-09-30** | Product + Engineering + Security (đã chốt 2026-09-30) | Prompt 9 được phép chạy về contract; auth cookie/bearer vẫn chờ D4 |
| D2 | Undo check-in | **Đã chốt 2026-10-02** | Product + Operations (đã chốt 2026-10-02) | Prompt 10 đóng: không có endpoint undo; sửa nhầm qua quy trình hỗ trợ có audit, giữ nguyên lịch sử check-in |
| D3 | Check-in summary | **Đã chốt 2026-10-02** | Product (đã chốt 2026-10-02) | Prompt 10 đóng: không có API thống kê; FRONTEND-029 tiếp tục hoãn đến khi Product duyệt yêu cầu, độ trễ và nguồn số liệu |
| D4 | Scanner auth (cookie/CSRF hay bearer) | **Đã chốt 2026-10-02** | Security/Identity (đã chốt 2026-10-02) | Prompt 8/9/16 dùng session cookie + CSRF; không thêm bearer/PDA |
| D5 | QR (thuật toán, payload, TTL, key custody) | **Đã chốt 2026-09-30** | Security/Identity + Product + Engineering (đã chốt 2026-09-30; phần `iss`/`aud` + overlap chốt 2026-10-02) | Phần cơ bản đã chốt 2026-09-30; 2026-10-02 chốt `iss`/`aud` riêng theo môi trường và điều kiện overlap: giữ public key đến khi token cuối cùng của key đó hết hạn cộng clock skew |
| D6 | Phân phối public key cho verifier | **Đã chốt 2026-10-02** | Security + Engineering (đã chốt 2026-10-02) | Duyệt contract `ITicketQrKeyProvider`: Admission chỉ nhận public key theo `kid`, không giữ cấu hình trùng, không nhận private key; cần xác nhận cập nhật key và hành vi fail-closed |
| D7 | Cách phát QR | **Đã chốt 2026-10-02** | Product + Engineering (đã chốt 2026-10-02) | Endpoint QR riêng `GET /api/v1/me/tickets/{ticketId}/qr`, sinh theo yêu cầu, `no-store`; không đưa token vào list vé, URL hay log |
| D8 | Staff authorization (Option A/B, provisioning owner) | **Đã chốt 2026-10-02** | Operations (đã chốt 2026-10-02) | Admission sở hữu assignment theo staff/show/gate; Operations cấp và thu hồi qua API quản trị có quyền riêng, MFA và audit; thu hồi có hiệu lực ở request kế tiếp |
| D9 | Seat/section snapshot trên vé | **Đã chốt 2026-09-30** | Product + Ticketing (đã chốt 2026-09-30) | Write-side đã xong, evidence local 2026-10-01; check-in read contract đã chốt theo D1 nhưng chưa triển khai, thuộc Prompt 9 và còn chờ D4, D6, D8, D11 |
| D10a | Nơi lưu liên kết ghế-vé | **Đã chốt 2026-09-30** | Engineering/Data owner + Product + Ticketing (đã chốt 2026-09-30) | Prompt 3 đã chạy trọn phần write-side, evidence local 2026-10-01: Booking chụp allocation kèm SeatLabel/SectionId/MapVersionId qua contract, issuer chép; dừng tạo order nếu thiếu metadata |
| D10b | Quyền sở hữu dữ liệu check-in + thứ tự migration | **Đã chốt 2026-09-30** | Engineering/Data owner + Operations (đã chốt 2026-09-30) | Prompt 6, Prompt 7, Prompt 9 |
| D11 | Trạng thái vé vs check-in, transaction liên module | **Đã chốt 2026-10-02** | Product + Engineering (đã chốt 2026-10-02) | Admission giữ trạng thái đã dùng trong `check_ins`; KHÔNG thêm `CheckedIn` vào `Ticket`. Ví không hiển thị `used`; nếu cần thì thiết kế read contract riêng. Staging phải kiểm chứng race scan/revoke |
| D12 | OPENAPI-BASEPATH-001 | **Đã chốt 2026-09-30** | API owner + Engineering (đã chốt 2026-09-30) | Prompt 2 được phép chạy (→ mọi task có đổi operation) |
| D13 | Hardening (rate limit, retention, SLA thu hồi) | **Đã chốt 2026-10-02** | Operations + Security (đã chốt 2026-10-02) | Baseline 120 request/phút/staff và 600/IP để thử trên staging; giữ idempotency hoàn tất 7 ngày, không xóa bản ghi đang xử lý; điều chỉnh theo tải đo được |
| D14 | Phase 11 FE (FRONTEND-027..029) | **Đã chốt 2026-10-02** | Product (đã chốt 2026-10-02) | Chấp nhận FRONTEND-027 và FRONTEND-028 đã làm; FRONTEND-029 tiếp tục hoãn đến khi D3/API thống kê được duyệt |
| D15 | Refund/revocation policy | **Chốt nguyên tắc 2026-10-02, còn hai câu hỏi con** | Product + Finance (đã chốt nguyên tắc; refund một phần và refund sau check-in **còn mở**) | Giữ auto-revoke khi refund đã hoàn tất, có xác minh và gắn đúng order; giữ nguyên lịch sử Accepted, thu hồi token cho lần dùng sau, ghi audit/manual-review signal. **Không thêm feature flag thay cho quyết định nghiệp vụ.** Nếu owner không chấp nhận chính sách này thì phải bảo đảm vé đã refund không dùng được trước khi tắt consumer |

#### Gói đề xuất đóng các blocker còn mở — ĐÃ ĐƯỢC CHỐT 2026-10-02

> Bảng này là **đề xuất trước khi owner chốt**. Owner đã chốt ngày 2026-10-02 (D2, D3, D4, D6, D7, D8, D11, D13, D14 và phần giá trị còn chờ của D5; D15 chốt nguyên tắc còn hai câu hỏi con). Giá trị chốt và người duyệt nằm ở mục từng D và bảng Lịch sử chốt — **đọc hai chỗ đó, không đọc bảng này như quyết định**.

Các phương án dưới đây để owner chấp thuận, phản bác hoặc sửa. Không cập nhật trạng thái D2/D3/D4/D6/D7/D8/D11/D13/D14/D15 hay các giá trị con của D5 thành "đã chốt" nếu chưa có giá trị + ngày + nhóm/người duyệt trong bảng lịch sử.

| Mục | Đề xuất cụ thể để owner duyệt | Mở khóa / ranh giới |
|---|---|---|
| D2 | Chọn (a): không có undo trong Phase 9; sửa scan nhầm qua quy trình support thủ công có audit, không xóa check-in history. Đưa workflow undo riêng sang PD sau MVP. | Prompt 10 bỏ endpoint undo; không chặn Prompt 9. |
| D3 | Chọn (a): không có summary API trong Phase 9. Gate stats chỉ làm sau khi Product duyệt API/consistency riêng. | Prompt 10 bỏ summary; FRONTEND-029 hoãn. |
| D4 | Chỉ hỗ trợ scanner SPA same-origin qua BFF/session cookie + CSRF cho unsafe methods trong Phase 9; không thêm bearer/PDA song song nếu chưa có thiết bị native được duyệt. | Prompt 8/9 dùng một auth contract; D4 không đổi route/body D1. |
| D5 (giá trị còn chờ Security) | `iss=urn:ticketing-platform:qr:prod`, `aud=urn:ticketing-platform:admission:prod`; non-prod dùng giá trị riêng. Đề xuất xoay private key 90 ngày. **Sửa điều kiện overlap:** verifier giữ mọi public key còn ký token chưa hết hạn, tối thiểu current + previous; chỉ xóa key khi token cuối cùng của key đó hết hạn + clock-skew. Đây là amendment cần Security duyệt vì current+previous đơn thuần không đủ nếu token còn hạn qua nhiều vòng rotation. | Prompt 5/6/9; Security duyệt literal `iss`/`aud`, chu kỳ và overlap policy. |
| D6 | **Khuyến nghị chấp thuận phương án (c) đang có trong code:** Admission lấy public key qua contract `ITicketQrKeyProvider` do Ticketing cung cấp; Admission không giữ bản cấu hình key trùng lặp. Contract chỉ trả public key theo `kid`; private key vẫn chỉ ở Ticketing secret store/HSM. Cần Security/Engineering xác nhận contract, khả năng cập nhật key khi rotation và hành vi khi provider lỗi. | Prompt 6; xác minh bằng source + test rotation/unknown `kid` và lỗi provider. Không đổi sang config/JWKS nếu owner chưa yêu cầu. |
| D7 | Chọn (b): endpoint riêng `GET /api/v1/me/tickets/{ticketId}/qr`, sinh theo yêu cầu, owner-scope, `Cache-Control: no-store`, không persist/log raw token. | Prompt 5/15; không trả QR trong list wallet. |
| D8 | Chọn Option B: Admission sở hữu assignment theo `(staffId, showId, gateId)`; chỉ thêm section scope nếu gate model thực sự cần. Operations là provisioning owner qua API admin nội bộ có permission riêng `admission.assignment.manage`, MFA/audit; không tạo FE quản trị trong Phase 9. Thu hồi có hiệu lực ở request kế tiếp. | Prompt 7/8/9; D13 chốt SLA và ngưỡng vận hành. |
| D11 | **Khuyến nghị chấp thuận cách hiện thực:** Admission sở hữu việc đã dùng qua `check_ins`; không thêm `CheckedIn` vào `Ticket`. Scan và revoke khóa cùng ticket row trong transaction dùng chung để serialize. Wallet không hiển thị `used`; scanner/check-in history là nguồn ở cửa. Cần owner xác nhận ranh giới này và yêu cầu nghiệp vụ nếu muốn ví hiển thị vé đã quét; khi đó thiết kế read contract riêng, không nhân đôi state trên Ticket. | Duyệt chính sách; staging gate vẫn phải chứng minh race scan/revoke và multi-replica. |
| D13 | Per authenticated staff: 120 request/phút; edge IP limit baseline 600 request/phút nếu gateway hiện có hỗ trợ (không thêm distributed limiter mới chỉ cho Phase 9). Giữ idempotency result 7 ngày sau completion; không dọn record in-progress, cảnh báo và xử lý stale riêng. Ghi metrics cho denied scans, không lưu raw token/PII từng lần từ chối. | Prompt 7/8/11; Operations duyệt ngưỡng và retention trước migration/cleanup job. |
| D14 | Chọn (b): duyệt FRONTEND-027 wallet/QR và FRONTEND-028 scanner cho Phase 11 sau API/auth gates; hoãn FRONTEND-029 đến khi D3 hoặc API summary khác được duyệt. Chốt acceptance trong task FE trước khi code. | Prompt 15/16 sau backend; Prompt 17 bị hoãn. |
| D15 | **Code đã tự revoke khi nhận `payment.refunded`; đây là hành vi hiện hữu, chưa phải chính sách đã duyệt.** Khuyến nghị Product/Finance ratify auto-revoke chỉ với refund hoàn tất, đã xác minh và gắn đúng order; xác nhận rõ cách xử lý partial refund, refund sau check-in, event trùng/sai thứ tự và retry. Với vé đã check-in: giữ nguyên lịch sử Accepted, revoke token/trạng thái vé cho các lần dùng sau, đồng thời đưa refund-after-entry vào audit/manual review. Consumer hiện không truyền `skipTicketIds`, nên thực tế revoke cả vé đã check-in; không mô tả là đang bỏ qua chúng. Không dùng feature flag đơn lẻ thay cho quyết định/policy. Nếu owner bác bỏ auto-revoke, phải có kế hoạch chuyển hành vi và xử lý refund đã phát sinh trước khi đổi code. | Prompt 4 trước hết đối chiếu event producer/consumer và test; chỉ sửa runtime sau quyết định owner. Bổ sung test theo policy duyệt, gồm refunded-after-check-in và replay. |

#### PD-010 — chi tiết từng mục

##### D1 — Check-in contract · **Đã chốt 2026-09-30**

- **Giá trị chốt (2026-09-30, owner — nhóm duyệt: Product + Engineering + Security):**
  1. **Route:** `POST /api/admission/check-ins`, body `{ showId, qrToken, gateId }`; **không** bắt buộc `deviceId`.
  2. **Idempotency:** `Idempotency-Key` bắt buộc, scope `(showId, staffActorId, key)`. Cùng key + cùng payload → replay response cũ; cùng key + payload khác → 409 `IDEMPOTENCY_KEY_REUSED`.
  3. **Response scan thành công** phải trả snapshot ghế để scanner hiển thị (ví dụ `seatLabel`, `sectionId`); **ghế không nằm trong QR**.
  4. **Trạng thái lỗi và mã HTTP** theo đúng bảng đề xuất D1 đã ghi (Accepted 200; AlreadyUsed 409 kèm `firstCheckedInAt` không PII; Revoked 409; WrongShow 422; InvalidToken/ExpiredToken 422; 401 chỉ dành cho staff auth).
  5. **Ranh giới với D4:** D1 chốt route/idempotency/response; D4 mới quyết định cookie + CSRF hay bearer cho scanner.
- **Tác động:** contract khớp domain Ticketing (`showId`) nên phải sửa `docs/api/openapi.yaml` (operation `/check-ins` hiện vẫn là `/api/v1/check-ins` với body archive `{token, eventId, deviceId}`) và regenerate client. Check-in đọc snapshot ghế từ bảng `tickets`, nên phần dữ liệu ghế phải có trước (xem D9/D10a).
- **Còn mở, không thuộc D1:** D4 (cơ chế xác thực), D2 (undo), D3 (summary), D8 (staff authorization).
- **Chặn:** Prompt 9 được phép chạy về contract nhưng phần auth chờ D4.

##### D2 — Undo check-in · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Product + Operations):** không thêm endpoint undo trong Phase 9. Sửa quét nhầm qua quy trình hỗ trợ có audit; giữ nguyên lịch sử check-in.

- **Câu hỏi:** Phase 9 có endpoint undo không; nếu có thì ai được undo (permission/step-up), điều kiện trạng thái/thời gian, reason bắt buộc, audit và cách xử lý race undo vs lần quét mới?
- **Lựa chọn:** (a) không có undo trong Phase 9, sửa sai bằng support thủ công có audit; (b) có undo trong Phase 9 với workflow supervisor; (c) để [PD-012](#pd-012-undo-check-in) sau MVP.
- **Tác động:** (a) giữ scope Phase 9 nhỏ nhưng không có đường sửa scan nhầm ngoài DB và cần runbook; (b) thêm endpoint, permission, audit và transaction race → tăng rủi ro chống quét lặp; (c) không ảnh hưởng Phase 9.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (a) — không có undo trong Phase 9, nếu Ops cần thì mở PD riêng.
- **Chặn:** Prompt 10 (phần undo). Prompt 9 chỉ tạo endpoint undo khi D2 duyệt.

##### D3 — Check-in summary · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Product):** hoãn API thống kê và FRONTEND-029 đến khi Product chốt yêu cầu, độ trễ và nguồn số liệu. Không dựng UI mock trong thời gian chờ.

- **Câu hỏi:** có endpoint summary trong Phase 9 không; nếu có thì route và fields là gì (`acceptedCount`/`totalIssued`, có theo gate không), ai được xem và độ trễ dữ liệu chấp nhận được là bao nhiêu? Lưu ý route `.../summary` trong đề xuất khác `.../stats` đang ghi ở `docs/module-admission/02-ky-thuat.md`.
- **Lựa chọn:** (a) không có trong Phase 9; (b) `GET /api/admission/shows/{showId}/summary` ở ADMISSION-003; (c) đặt ở module khác/analytics.
- **Tác động:** (a) scanner và FE chưa có màn hình tổng, gate stats chưa làm được; (b) thêm aggregate query, scope show/gate và test độ chính xác, phải nêu rõ consistency để không hiển thị số liệu sai; (c) thêm dependency vòng giữa Admission và module báo cáo.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (a) cho Phase 9; nếu cần thì (b) với `acceptedCount`/`totalIssued`, theo gate nếu owner duyệt.
- **Chặn:** Prompt 10 (phần summary); Prompt 17 (FRONTEND-029) cần thêm D14.

##### D4 — Scanner auth · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Security/Identity):** giữ scanner SPA same-origin dùng session cookie và CSRF; chưa thêm bearer/PDA.

- **Câu hỏi:** scanner chạy trên SPA same-origin (BFF) hay app native/PDA; nếu SPA: cookie + CSRF bắt buộc cho POST; nếu native: bearer/service token và bỏ CSRF — MVP có app native/PDA không và token được cấp/provision thế nào?
- **Lựa chọn:** (a) SPA same-origin BFF + cookie + CSRF; (b) bearer cho native/PDA; (c) hỗ trợ cả hai ngay trong Phase 9.
- **Tác động:** (a) khớp `docs/security/authentication-authorization.md` và precedent `/me/tickets`; phải sửa security/CSRF trong OpenAPI, CORS và credential handling; (b) cần thiết kế token provisioning/lifecycle, không áp CSRF, CORS mở hơn; (c) tăng diện tích bảo mật và khối lượng test.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (a); chỉ chuyển (b) khi có app native/PDA.
- **Chặn:** Prompt 8, Prompt 9, Prompt 16; ảnh hưởng Prompt 2 (auth/CSRF mapping trong spec).

##### D5 — QR · **Đã chốt 2026-09-30, bổ sung 2026-10-02**

**Bổ sung chốt 2026-10-02 (Security/Identity):** iss/aud riêng theo từng môi trường. Khi xoay khóa, giữ public key đến khi **token cuối cùng ký bằng khóa đó hết hạn cộng clock skew** — overlap không dừng ở current+previous. Cần xác nhận literal, chu kỳ và thời gian overlap; kiểm chứng trên staging (gate mục 5).

- **Giá trị chốt (2026-09-30, owner — nhóm duyệt: Security/Identity + Product + Engineering):**
  1. **Thuật toán:** token ký **ES256** bằng **key riêng**, tách khỏi signing cert access token của Identity.
  2. **Payload chỉ gồm:** `ticketId`, `showId`, `tokenVersion`, `kid`, `iss`, `aud`, `iat`, `exp` — **không PII, không seat** (đúng D9).
  3. **TTL:** hết show **+ 24 giờ**.
  4. **Xoay vòng key:** trong giai đoạn rotation cho phép xác minh **cả key hiện tại và key trước đó**.
  5. **Còn để Security chốt:** giá trị `iss`/`aud` và chu kỳ rotation.
- **Tác động:** D5 **không** chặn Prompt 3; verifier cần public key theo `kid` nên phân phối key là D6; DB vẫn là nguồn trạng thái used/revoked.
- **Chặn:** Prompt 5, Prompt 6, Prompt 9 vẫn chờ D6 (kênh public key) và các giá trị Security còn mở.

##### D6 — Phân phối public key cho verifier · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Security + Engineering):** duyệt contract ITicketQrKeyProvider hiện có — Admission chỉ nhận public key theo kid, không giữ cấu hình trùng và không nhận private key. Cần xác nhận cập nhật key khi rotation và hành vi fail-closed khi provider lỗi.

- **Câu hỏi:** Admission nhận public key QR qua kênh nào — config tĩnh, endpoint JWKS nội bộ, hay abstraction trong `Ticketing.Contracts`?
- **Lựa chọn:** (a) config public keys; (b) endpoint JWKS nội bộ; (c) abstraction trong `Ticketing.Contracts`.
- **Tác động:** (a) đơn giản nhất, rotate bằng config/deploy nhưng verifier phải reload an toàn khi key đổi; (b) động nhưng cần auth/network, cache và xử lý khi JWKS không sẵn có; (c) đúng boundary module nhưng thêm abstraction/contract phải duy trì.
- **Đề xuất kỹ thuật (chưa phải quyết định):** chưa chốt giữa (a) và (c) — (a) khi số key nhỏ, (c) khi muốn Admission không đọc cấu hình Ticketing; Admission chỉ nhận public key, không bao giờ có private key.
- **Chặn:** Prompt 6.

##### D7 — Cách phát QR · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Product + Engineering):** endpoint QR riêng, sinh theo yêu cầu,
o-store; không đưa token vào list vé, URL hay log.

- **Câu hỏi:** QR trả trong `GET /me/tickets` hay ở endpoint riêng `GET /me/tickets/{id}/qr`; có sinh theo yêu cầu và không lưu raw token trong DB/cache không?
- **Lựa chọn:** (a) nhúng trong `GET /me/tickets`; (b) endpoint riêng.
- **Tác động:** (a) ít round-trip nhưng mọi lần mở danh sách vé đều trả token → rủi ro rò rỉ qua log/CDN/cache và tăng tải ký; (b) chỉ tải token khi mở vé, dễ áp `Cache-Control: no-store`, đổi lại thêm một request.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (b), sinh theo yêu cầu, không lưu raw token trong DB/cache.
- **Chặn:** Prompt 5; Prompt 15 (FRONTEND-027).

##### D8 — Staff authorization · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Operations):** Admission sở hữu assignment theo staff/show/gate; Operations cấp và thu hồi qua API quản trị có quyền riêng, MFA và audit; thu hồi phải có hiệu lực ở request kế tiếp.

- **Câu hỏi:** chọn Option A (permission org-scoped + assignment ở module/claims) hay Option B (bảng assignment do Admission sở hữu)? **Ai là provisioning owner** (cấp assignment qua API/UI nào), scope tối thiểu là show + gate/section, và SLA thu hồi sau khi thu hồi là bao lâu?
- **Lựa chọn:** (A) permission org-scoped + assignment hiện hữu; (B) bảng assignment do Admission sở hữu.
- **Tác động:** (A) ít schema mới nếu đã có assignment service, nhưng phải tránh stale claim và cần chỗ cấp assignment; (B) thêm schema, migration, API quản trị và audit, precision gate/section tốt, thu hồi hiệu lực ngay; cả hai đều cần `checkin.execute` kiểm server-side mỗi request và `org_staff` không đủ quyền check-in.
- **Đề xuất kỹ thuật (chưa phải quyết định):** Option B `(staffId, showId, gateId/section, permission, validFrom, validUntil, revokedAt, grantedBy)`; permission `checkin.execute` chỉ có tác dụng kèm assignment; thu hồi hiệu lực ngay; audit grant/revoke. **Provisioning owner: `[ĐỂ MỞ]`** — cần owner chỉ định trước khi thiết kế API quản trị.
- **Chặn:** Prompt 7 (nếu B thì assignment nằm trong cùng chain migration), Prompt 8, Prompt 9.

##### D9 — Seat/section snapshot trên vé · **Đã chốt 2026-09-30**

- **Giá trị chốt (2026-09-30, owner — nhóm duyệt: Product + Ticketing):**
  1. **Phương án (c) — snapshot đầy đủ vé reserved:** vé được gán ghế lưu `InventoryUnitId`, `SeatLabel`, `SectionId`, `MapVersionId` tại thời điểm phát hành; vé GA để các trường ghế là `null`. Phương án chỉ lưu `SectionId` bị loại vì vé đã phát hành vẫn không cho biết khách được giữ ghế nào.
  2. **MVP có bán ghế cụ thể**, với điều kiện luồng chọn và giữ ghế hiện có thuộc phạm vi MVP.
  3. **Check-in hiển thị ghế** để nhân viên đối chiếu trực quan; **không** đưa ghế vào QR và **không** yêu cầu scanner gửi ghế lên để xác thực. Nội dung QR vẫn theo D5.
  4. **Điều kiện bắt buộc trước khi triển khai:** phải lưu được liên kết ổn định giữa ghế đã giữ và vé được phát hành. **Không** được ghép ghế với ordinal bằng cách sắp xếp ID. Cần giữ allocation qua bước tạo order, hoặc có một liên kết bền vững giữa `OrderItem` và `InventoryUnit`; phần này phải phối hợp với D10 về ownership và thứ tự migration.
- **Tác động:** migration additive trên bảng `tickets` của Ticketing (cột nullable), unique/index theo ghế, cập nhật `TicketIssuer` và `TicketQueries`, và phải chạy lại evidence issuance trên PostgreSQL (report TICKETING-001 ngày 2026-09-27) vì shape vé và dữ liệu đã phát hành đổi. Không đưa ghế vào QR.
- **Evidence triển khai (2026-09-30 → 2026-10-01, LOCAL PostgreSQL 16 — chưa staging/production):** 4 cột ghế đã có trên `tickets` (migration `20260930163229_AddTicketSeatSnapshot`); Booking ghi allocation bền vững kèm metadata lúc tạo order (migration `20261001155110_AddOrderItemSeatAllocation`, theo D10a); `TicketIssuer` chép snapshot từ contract Booking và dừng issuance khi số allocation lệch. Test PostgreSQL local xanh (`BookingSeatAllocationTests`, `TicketIssuancePostgresTests`). Chi tiết và giới hạn: [report TICKETING-001 mục C](../reports/2026-09-27-ticketing-001-tickets-paypal-approval.md).
- **Điều kiện còn mở:** phần **đọc** ghế ở check-in (contract theo D1) chưa có — `GET /api/v1/me/tickets` và schema `Ticket` trong OpenAPI chưa có trường ghế.
- **Chặn:** write-side (Prompt 3) đã xong về mặt local; D9 còn chặn phần check-in đọc/hiển thị ghế (Prompt 9), vốn còn chờ D4, D6, D8, D11.

##### D10a — Nơi lưu liên kết ghế–vé · **Đã chốt 2026-09-30**

- **Giá trị chốt (2026-09-30, owner — nhóm duyệt: Engineering/Data owner + Product + Ticketing):**
  1. Phương án **(i) — Booking lưu allocation bền vững ngay khi tạo order**, dùng bảng riêng `OrderItemSeatAllocation` (`OrderItemId`, `TicketOrdinal`, `InventoryUnitId`, `SeatLabel`, `SectionId`, `MapVersionId`); **không** thêm `InventoryUnitId` vào `OrderItem` vì một dòng order đại diện cho nhiều vé.
  2. Allocation được ghi **trong cùng transaction** chuyển hold → order và **được giữ lại** sau khi hold hết hạn/reclaim (nó trỏ tới `order_items`, không trỏ tới `hold_items`).
  3. `TicketOrdinal` gán theo **thứ tự lựa chọn được lưu rõ ràng**; **không** sắp xếp ID để suy ra ghế.
  4. **GA không tạo dòng allocation.**
  5. Lúc phát hành, issuer **kiểm tra số allocation khớp số vé reserved** rồi mới ghi snapshot; lệch thì **dừng issuance**, không phát vé thiếu snapshot.
- **Tác động:** Booking thêm migration (bảng allocation + thứ tự lựa chọn trên `hold_items`) và **migration của Booking phải chạy trước khi bật issuer mới**. Vì `OrderItem` gom theo TicketType và mỗi TicketType hoặc toàn reserved hoặc toàn GA, đối chiếu "số allocation == Quantity" là đủ để biết dòng order đó là reserved hay GA.
  6. **Phương án (b) — Booking chụp luôn metadata ghế vào dòng allocation** tại thời điểm tạo order: `SeatLabel` (nhãn ghế), `SectionId` (section của hạng vé reserved) và `MapVersionId` (map version của show lúc mua). Issuer **chỉ chép** các giá trị này lên `Ticket`, không tự tra Inventory/Catalog.
  7. **Metadata chỉ lấy qua contract ổn định** của Inventory/Catalog, **không đọc DbContext nội bộ** của các module đó: Booking dùng `IInventoryItemMetadataReader` (Inventory) và `ICatalogTicketTypeReader.SeatMapSectionId` + `ICatalogShowMapReader` (Catalog); Ticketing đọc allocation qua contract Booking `IOrderSeatAllocationReader`. MapDefinition không cần hỏi vì section và map version đã có trong Catalog.
  8. **Không để issuer tra `Show.MapVersionId` hiện tại** — show có thể đã bỏ/đổi map sau khi mua, và vé sẽ mang map version không còn áp dụng. Vé giữ đúng ảnh chụp lúc mua, xuyên suốt đến lúc thanh toán và phát hành.
  9. **Tại thời điểm allocation, nếu không xác định được section hoặc map version cho ghế reserved thì DỪNG tạo order** (không tạo order thiếu snapshot để rồi mới dừng lúc phát hành).
- **Câu hỏi còn mở:** không còn. Lựa chọn (a) và (c) bị loại vì (a) làm issuer phụ thuộc chéo module và lấy `MapVersionId` ở thời điểm phát hành, (c) để vé reserved không hiển thị được ghế ở check-in (D1).
- **Evidence triển khai (2026-10-01, LOCAL PostgreSQL 16 — chưa staging):** migration Booking `20261001155110_AddOrderItemSeatAllocation` và Ticketing `20260930163229_AddTicketSeatSnapshot`; `CreateHoldHandler` lưu `SelectionOrdinal`, `CreateOrderHandler` từ chối **trước khi ghi order** khi thiếu section/map version/thứ tự lựa chọn, `TicketIssuer` chép snapshot qua `IOrderSeatAllocationReader` và dừng khi số allocation lệch. Test local xanh. Chi tiết: [report TICKETING-001 mục C](../reports/2026-09-27-ticketing-001-tickets-paypal-approval.md).
- **Giới hạn cần owner biết:** đúng câu chốt "số allocation == `Quantity` là đủ để phân biệt reserved/GA", một dòng order **không có** dòng allocation nào sẽ bị coi là GA — issuer không tự tra Catalog để phân biệt và không sửa trong task đó. Vì vậy Prompt 9 không được suy "vé có ghế" chỉ từ cột ghế `NULL`. `Down` của cả hai migration xóa bảng/cột mới ⇒ ưu tiên rollback binary giữ schema hoặc roll-forward.
- **Chặn:** không còn chặn cho Prompt 3 — Booking ghi allocation kèm metadata, issuer chép snapshot. Phần check-in đọc ghế theo D1 vẫn thuộc Prompt 9.

##### D10b — Quyền sở hữu dữ liệu check-in + thứ tự migration · **Đã chốt 2026-09-30**

- **Giá trị chốt (2026-09-30, owner — nhóm duyệt: Engineering/Data owner + Operations):**
  1. **Admission sở hữu** bảng `check_ins` và idempotency store.
  2. **Có FK** tới `tickets` thông qua principal của Ticketing dùng `ExcludeFromMigrations()`.
  3. **Thứ tự migration:** Booking → Ticketing → Admission.
  4. **Rollback:** sau khi đã có dữ liệu vé/check-in, rollback schema có nguy cơ mất dữ liệu ⇒ ưu tiên **roll-forward** hoặc **rollback binary giữ nguyên schema**.
- **Tác động:** ràng buộc DB mạnh nhất cho check-in; rollback `Down` phải chặn khi đã có dữ liệu phát hành; đây là lý do D10 được tách khỏi D10a để chốt luồng vé mà không gộp tranh luận ownership check-in.
- **Chặn:** Prompt 6, Prompt 7, Prompt 9.

##### D11 — Trạng thái vé vs check-in và transaction liên module · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Product + Engineering):** Admission giữ trạng thái đã dùng trong check_ins, KHÔNG thêm CheckedIn vào Ticket; ví không hiển thị used hiện tại, nếu cần thì thiết kế read contract riêng. Staging phải kiểm chứng race scan/revoke.

- **Câu hỏi:** check-in có đổi trạng thái vé ở Ticketing không, hay "đã dùng" chỉ suy ra từ `check_ins` của Admission? Ticket wallet lấy trạng thái used từ đâu — Ticketing compose Admission read contract hay wallet không hiển thị used? Race revoke vs scan serialize bằng cơ chế nào?
- **Lựa chọn:** (a) Admission sở hữu used + contract Ticketing có lock/conditional validation trong shared unit of work; (b) Ticketing đổi `Ticket.Status` khi check-in; (c) eventual consistency, owner chấp nhận cửa sổ vé đã revoke vẫn check-in được.
- **Tác động:** (a) chặn được race nhưng cần shared transaction/lock giữa hai module, thứ tự khóa và deadlock/retry phải rõ; (b) đồng bộ trạng thái nhưng đưa nghiệp vụ Admission vào Ticketing và có thể mâu thuẫn với lịch sử check-in; (c) đơn giản nhất nhưng phải được owner ký nhận rủi ro chấp nhận vé đã revoke.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (a) — không đổi trạng thái vé khi check-in; Admission sở hữu used; cần contract thao tác Ticketing có đồng bộ hóa (lock/conditional validation trên ticket row) được gọi trong shared unit of work để một bên serialize trước; revoke và check-in phải dùng cùng điểm serialize. Chỉ đọc status/tokenVersion rồi ghi ở DbContext khác **không đủ** chống race. Nếu kiến trúc hiện tại không hỗ trợ shared transaction/lock thì dừng và xin owner duyệt (c) kèm rủi ro.
- **Chặn:** Prompt 6, Prompt 9; ảnh hưởng Prompt 4, Prompt 5, Prompt 15.

##### D12 — OPENAPI-BASEPATH-001 · **Đã chốt 2026-09-30**

- **Giá trị chốt (2026-09-30, owner — nhóm duyệt: API owner + Engineering):**
  1. **Giữ route runtime, sửa OpenAPI.** Không migrate `/api/catalog/...`, `/api/inventory/...`, `/api/map/...`, `/api/booking/...`, `/api/payments/...` sang `/api/v1/...` vì làm vậy sẽ đổi URL runtime và ảnh hưởng call site, test và tài liệu.
  2. **Base path theo pattern đã có precedent:** `servers: /api` cho nhóm Catalog, `servers: /api/inventory` cho availability; global `/api/v1` chỉ giữ cho route thực sự ở phiên bản đó. Đổi `servers` thường không đổi path key sinh ra; chỉ đổi/chuyển path key mới ảnh hưởng type key trong `api.generated.ts`.
  3. **Hai operation public list/detail:** bỏ `GET /events` trùng chức năng, giữ `GET /catalog/events` và sửa parameters/response cho khớp runtime (`q`, `category`, `sort`, `page`/`pageSize`, `PublicEventDto` trong `PagedResult`). `GET /events/{eventId}` chuyển thành `GET /catalog/events/{eventId}` cạnh operation `PUT` đã có, rồi sửa schema response cho khớp `PublicEventDto`.
  4. **Đính chính nhận định cũ:** endpoint chi tiết event **có tồn tại** ở `/api/catalog/events/{id}`. Nhận định trong [báo cáo readiness](../reports/2026-09-30-phase-9-admission-readiness.md) rằng endpoint chi tiết "không tồn tại" là không chính xác: route tồn tại nhưng không khớp URL resolve được từ spec và response schema cần đối chiếu lại.
- **Phạm vi chốt kèm:** mô tả OpenAPI toàn cục phải phản ánh auth tùy operation (bearer, session cookie, `security: []`); component `Idempotency-Key` chỉ mô tả tên/header/validation, còn scope và semantics replay viết riêng theo từng operation; check-in quyết định độc lập theo D1, không kế thừa semantics Booking/Payment.
- **Tác động:** không đổi URL runtime nên không đổi hành vi call site hiện có; `api.generated.ts` đổi type key (bỏ `/events`, thêm `get` vào `/catalog/events/{eventId}`) nên phải regenerate và typecheck; phải rà auth/CSRF theo từng operation trước khi coi spec là đúng.
- **Còn mở, không thuộc D12:** D4 (loại client của scanner) chưa chốt nên không sửa security/CSRF của operation `/check-ins`; contract check-in vẫn chờ D1.
- **Chặn:** Prompt 2 được phép chạy từ 2026-09-30; các task sau vẫn chặn bởi D1/D4/D5.

##### D13 — Hardening · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Operations + Security):** dùng 120 request/phút/staff và 600/IP làm baseline thử trên staging; giữ idempotency hoàn tất 7 ngày, không xóa bản ghi đang xử lý; điều chỉnh theo tải đo được.

- **Câu hỏi:** rate limit check-in theo staff/gate/IP với ngưỡng bao nhiêu; retention và job dọn idempotency record giữ bao lâu; SLA thu hồi quyền/assignment sau khi thu hồi là bao lâu; có lưu và audit các lần quét bị từ chối không?
- **Lựa chọn:** (a) quota theo staff; (b) theo gate; (c) cả ba; retention idempotency ngắn hoặc dài.
- **Tác động:** (a)/(b)/(c) khác nhau ở cardinality và nơi đặt quota; retention ngắn làm mất replay hợp lệ, retention dài giữ dữ liệu lâu hơn; phải chốt trước schema và cleanup behavior vì ảnh hưởng migration và job dọn; không được xóa key còn trong cửa sổ retry.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (c) với quota tham chiếu 120/phút/staff như đề xuất ở ADMISSION-001; retention ≥ cửa sổ retry của scanner; không xóa record đang in-progress.
- **Chặn:** Prompt 7 (retention/cleanup), Prompt 8 (SLA thu hồi), Prompt 11.

##### D14 — Phase 11 FE (FRONTEND-027..029) · **Đã chốt 2026-10-02**

**Giá trị chốt 2026-10-02 (Product):** chấp nhận FRONTEND-027 và FRONTEND-028 đã làm; tiếp tục hoãn FRONTEND-029 đến khi D3/API thống kê được duyệt.

- **Câu hỏi:** FRONTEND-027 (wallet/QR), 028 (staff scanner), 029 (gate stats) có được duyệt cho Phase 11 không; priority và acceptance criteria là gì, hay để backlog?
- **Lựa chọn:** (a) duyệt cả 027..029 ở Phase 11; (b) duyệt một phần; (c) để backlog.
- **Tác động:** (a) có backlog FE ngay sau API nhưng cần acceptance được duyệt trước; (b) phải cắt scope theo API tương ứng; (c) không đẩy UI lên trước API. Cả ba đều không được đưa UI vào Phase 9.
- **Đề xuất kỹ thuật (chưa phải quyết định):** giữ 027..029 ở Phase 11 sau API; `docs/00-tong-quan/goi-viec.md` tiếp tục ghi nhãn "đề xuất" cho tới khi owner chốt priority/acceptance.
- **Chặn:** Prompt 15, 16, 17.

##### D15 — Refund/revocation policy · **Chốt nguyên tắc 2026-10-02 — còn hai câu hỏi con**

**Giá trị chốt 2026-10-02 (Product + Finance):** giữ auto-revoke khi refund đã hoàn tất, có xác minh và gắn đúng order; giữ nguyên lịch sử Accepted, thu hồi token cho lần sử dụng sau, ghi audit/manual-review signal. **Không thêm feature flag làm thay cho quyết định nghiệp vụ.** **Còn mở:** refund một phần, và refund sau khi vé đã check-in. **Điều kiện:** nếu owner không chấp nhận chính sách này thì phải bảo đảm vé đã refund không tiếp tục dùng được trước khi tắt consumer.

- **Câu hỏi:** PD-008 refund policy và consumer `payment.refunded` có cho phép revoke tự động trong trường hợp nào; event semantics, owner và quy trình exception/manual review là gì?
- **Lựa chọn:** (a) chỉ implement revoke path sau Product/Finance approval; (b) revoke tự động theo event đã xác minh; (c) không auto-revoke trong Phase 9, operator thủ công.
- **Tác động:** (a) an toàn nhất nhưng chặn TICKETING-003 và gate cuối; (b) cần event semantics, idempotency và exception path trước khi check-in dựa vào trạng thái revoked; (c) không có consumer → Admission chỉ còn revoke thủ công.
- **Đề xuất kỹ thuật (chưa phải quyết định):** (a) — chỉ implement revoke path sau Product/Finance approval; consumer chỉ xử lý event đã xác minh và policy-approved.
- **Chặn:** Prompt 4 (TICKETING-003); ảnh hưởng Prompt 5, 9, 12, 13.

#### PD-010 — task chuỗi Phase 9/11 được phép bắt đầu và bị chặn

| Prompt | Task | Trạng thái | Lý do |
|---|---|---|---|
| 2 | OPENAPI-BASEPATH-001 | **Được phép chạy từ 2026-09-30** (D12 đã chốt) | Sửa spec theo D12: giữ route runtime, `servers` theo nhóm; rà auth/CSRF/Idempotency-Key; regenerate client rồi typecheck |
| 3 | TICKETING-001 seat/section snapshot | **Hoàn tất phần write-side (evidence LOCAL 2026-10-01 — chưa staging)** | D9 + D10a đã chốt 2026-09-30: Booking ghi `OrderItemSeatAllocation` kèm `SeatLabel`/`SectionId`/`MapVersionId` lúc tạo order qua contract Inventory/Catalog, issuer chép snapshot lên `Ticket` và dừng khi số allocation lệch; test PostgreSQL local xanh. D1 chỉ ảnh hưởng phần check-in đọc ghế (Prompt 9) |
| 4 | TICKETING-003 refund/revocation | **Bị chặn** | D15 còn mở |
| 5 | TICKETING-002 QR signer + API vé của tôi | **Bị chặn** | D5 đã chốt 2026-09-30 (ES256, key riêng, payload không PII/seat, exp = hết show + 24h) nhưng còn chờ `iss`/`aud` + chu kỳ rotation do Security chốt, D6 (kênh public key), D7, D11 |
| 6 | Hợp đồng liên module Ticketing ↔ Admission | **Bị chặn** | D5 đã chốt, D10b đã chốt; còn chờ D6, D11 |
| 7 | Admission persistence + assignment | **Bị chặn** | D10b đã chốt 2026-09-30 (Admission sở hữu `check_ins` + idempotency, FK qua Ticketing principal, thứ tự Booking → Ticketing → Admission, rollback ưu tiên roll-forward) nhưng còn chờ D8, D13; không tạo schema giả định |
| 8 | Staff authorization | **Bị chặn** | D4, D8 (kể cả provisioning owner), D13 còn mở |
| 9 | Check-in API + idempotency | **Bị chặn** | D1 đã chốt 2026-09-30 (route/body/idempotency/response) và D10b đã chốt; còn chờ D4 (cookie vs bearer), D8, D11, D6; phụ thuộc Prompt 2, 4–8 |
| 10 | Summary / undo | **Bị chặn** | D2, D3 còn mở |
| 11 | Observability và hardening | **Bị chặn** | D13 còn mở; phụ thuộc Prompt 9 |
| 12 | Nghiệm thu local Phase 9 | **Bị chặn** | Phụ thuộc implementation ở Prompt 3–11 |
| 13 | Docs/report Phase 9 | **Bị chặn** | Phụ thuộc implementation và verification ở Prompt 3–12 |
| 14 | Bàn giao gate staging cho Ops/Security | **Được phép bắt đầu** | Chỉ soạn checklist, mọi mục để trạng thái "chưa thực hiện"; không phụ thuộc D1–D15 |
| 15 | FRONTEND-027 wallet/QR | **Bị chặn** | D14 còn mở; cần D11 cho trạng thái used; phụ thuộc TICKETING-002 |
| 16 | FRONTEND-028 staff scanner | **Bị chặn** | D14 còn mở; cần D4, D8 và check-in API |
| 17 | FRONTEND-029 gate stats | **Bị chặn** | D14 còn mở; cần D3 và API ADMISSION-003 |
| 18 | Merge | **Bị chặn** | Chỉ thực hiện khi được yêu cầu rõ và mọi verification bắt buộc đã đạt |

#### PD-010 — lịch sử chốt

| Ngày | Nhóm/người chốt | Mục | Giá trị chốt | Tác động |
|---|---|---|---|---|
| 2026-09-30 | Owner — nhóm duyệt API owner + Engineering | D12 | Giữ route runtime và sửa OpenAPI; `servers: /api` cho nhóm Catalog, `servers: /api/inventory` cho availability; bỏ `GET /events`; `GET /events/{eventId}` → `GET /catalog/events/{eventId}`; auth mô tả theo operation; `Idempotency-Key` chỉ mô tả chung, semantics riêng theo operation | Không đổi URL runtime hay call site; `api.generated.ts` đổi type key nên phải regenerate + typecheck; không sửa security/CSRF của `/check-ins` (chờ D4, D1) |
| 2026-09-30 | Owner — nhóm duyệt Product + Ticketing | D9 | Vé reserved snapshot đầy đủ `InventoryUnitId`/`SeatLabel`/`SectionId`/`MapVersionId` tại lúc phát hành, GA để null; MVP có bán ghế cụ specific; check-in hiển thị ghế, không đưa ghế vào QR | Cần migration additive + cập nhật issuer/read API và chạy lại evidence issuance PostgreSQL; **chưa triển khai được** vì chỗ lưu liên kết bền vững OrderItem ↔ InventoryUnit và thứ tự migration thuộc D10 (còn mở) |
| 2026-09-30 | Owner — nhóm duyệt Product + Engineering + Security | D1 | `POST /api/admission/check-ins`, body `{showId, qrToken, gateId}` không bắt buộc `deviceId`; `Idempotency-Key` bắt buộc scope `(showId, staffActorId, key)`, cùng key + cùng payload replay, khác payload → 409 `IDEMPOTENCY_KEY_REUSED`; response scan trả snapshot ghế (`seatLabel`, `sectionId`) và ghế không nằm trong QR; mã lỗi theo bảng đề xuất D1; auth để D4 | Phải sửa operation `/check-ins` trong OpenAPI (đang là `/api/v1/check-ins` + body archive) và regenerate client; check-in đọc ghế từ `tickets` nên phụ thuộc D9/D10a |
| 2026-09-30 | Owner — nhóm duyệt Security/Identity + Product + Engineering | D5 | Token QR ký ES256 bằng key riêng; payload `ticketId, showId, tokenVersion, kid, iss, aud, iat, exp`, không PII và không seat; `exp` = hết show + 24h; xoay vòng cho phép xác minh key hiện tại và key trước đó | Không chặn Prompt 3; verifier cần public key theo `kid` nên D6 chưa chốt chặn Prompt 5/6; Security còn chốt `iss`/`aud` và chu kỳ rotation |
| 2026-09-30 | Owner — nhóm duyệt Engineering/Data owner + Product + Ticketing | D10a | Booking lưu allocation bền vững khi tạo order qua bảng `OrderItemSeatAllocation (OrderItemId, TicketOrdinal, InventoryUnitId, SeatLabel, SectionId, MapVersionId)`; ghi trong cùng transaction, giữ sau khi hold reclaim; `TicketOrdinal` theo thứ tự lựa chọn được lưu rõ ràng, không sắp xếp ID; GA không có dòng allocation; issuer đối chiếu số allocation rồi chép snapshot, lệch thì dừng issuance; metadata ghế lấy qua contract ổn định của Inventory/Catalog (không đọc DbContext nội bộ module khác), Ticketing đọc allocation qua contract Booking; chụp lúc tạo order và giữ nguyên tới thanh toán + phát hành, issuer không tra `Show.MapVersionId` hiện tại; thiếu section hoặc map version lúc allocation thì dừng tạo order | Booking thêm migration (bảng allocation kèm metadata + thứ tự lựa chọn trên `hold_items`) và phải chạy trước khi bật issuer; thêm contract `ICatalogShowMapReader`, `IInventoryItemMetadataReader`, `IOrderSeatAllocationReader` |
| 2026-09-30 | Owner — nhóm duyệt Engineering/Data owner + Operations | D10b | Admission sở hữu `check_ins` + idempotency store, có FK tới `tickets` qua Ticketing principal `ExcludeFromMigrations()`; thứ tự migration Booking → Ticketing → Admission; sau khi có dữ liệu thì ưu tiên roll-forward hoặc rollback binary giữ schema | Ràng buộc DB mạnh nhất cho check-in; rollback `Down` phải chặn khi đã có dữ liệu phát hành |
| 2026-10-02 | Owner — nhóm duyệt Product + Operations | D2 | Không thêm endpoint undo trong Phase 9. Sửa nhầm qua quy trình hỗ trợ có audit; giữ lịch sử check-in | Prompt 10 đóng phần undo; không cần code. Không có đường ghi đè kết quả quét |
| 2026-10-02 | Owner — nhóm duyệt Product | D3 | Hoãn API thống kê và FRONTEND-029 đến khi Product chốt yêu cầu, độ trễ và nguồn số liệu | Prompt 10 đóng phần summary; Prompt 17 **dừng** (không dựng UI đọc số liệu từ state cục bộ của scanner) |
| 2026-10-02 | Owner — nhóm duyệt Security/Identity | D4 | Giữ scanner SPA same-origin dùng session cookie và CSRF; chưa thêm bearer/PDA | Đã hiện thực đúng; không mở cửa auth thứ hai |
| 2026-10-02 | Owner — nhóm duyệt Security/Identity | D5 (phần còn chờ) | `iss`/`aud` riêng theo môi trường. Khi xoay khóa, giữ public key đến khi token cuối cùng ký bằng khóa đó hết hạn **cộng clock skew** | Bổ sung cho D5 2026-09-30: overlap không dừng ở current+previous. Cần kiểm chứng trên staging (gate mục 5) |
| 2026-10-02 | Owner — nhóm duyệt Security + Engineering | D6 | Duyệt contract `ITicketQrKeyProvider` hiện có: Admission chỉ nhận public key theo `kid`, không giữ cấu hình trùng và không nhận private key | Xác nhận phương án (c) đã hiện thực. Còn hai việc cần kiểm chứng bằng test: cập nhật key khi rotation và hành vi **fail-closed** khi provider lỗi |
| 2026-10-02 | Owner — nhóm duyệt Product + Engineering | D7 | Endpoint QR riêng, sinh theo yêu cầu, `no-store`; không đưa token vào list vé, URL hay log | `GET /api/v1/me/tickets/{ticketId}/qr` đã hiện thực và đã khai trong OpenAPI (`4dc3114`) |
| 2026-10-02 | Owner — nhóm duyệt Operations | D8 | Admission sở hữu assignment theo staff/show/gate; Operations cấp và thu hồi qua API quản trị có quyền riêng, MFA và audit; thu hồi có hiệu lực ở request kế tiếp | Đã hiện thực đúng. Operations xác nhận quy trình provisioning và người trực banh cổng |
| 2026-10-02 | Owner — nhóm duyệt Product + Engineering | D11 | Admission giữ trạng thái đã dùng trong `check_ins`; không thêm `CheckedIn` vào `Ticket`. Ví không hiển thị `used`; nếu cần thì thiết kế read contract riêng | Đã hiện thực đúng. Staging phải kiểm chứng race giữa scan và revoke (gate mục 4) |
| 2026-10-02 | Owner — nhóm duyệt Operations + Security | D13 | Baseline 120 request/phút/staff và 600/IP để thử trên staging; giữ idempotency hoàn tất 7 ngày, không xóa bản ghi đang xử lý; điều chỉnh theo tải đo được | Mặc định trong `appsettings.json` đã khớp; ngưỡng cuối cùng phải duyệt sau khi đo tải staging |
| 2026-10-02 | Owner — nhóm duyệt Product | D14 | Chấp nhận FRONTEND-027 và FRONTEND-028 đã làm; tiếp tục hoãn FRONTEND-029 đến khi D3/API thống kê được duyệt | FE-027/028 chuyển từ "đề xuất" sang "được duyệt"; FE-029 vẫn bị D3 chặn |
| 2026-10-02 | Owner — nhóm duyệt Product + Finance | D15 | **Nguyên tắc:** giữ auto-revoke khi refund đã hoàn tất, có xác minh và gắn đúng order; giữ nguyên lịch sử Accepted, thu hồi token cho lần dùng sau, ghi audit/manual-review signal. Không thêm feature flag thay cho quyết định nghiệp vụ. **Còn mở:** refund một phần và refund sau khi vé đã check-in | Consumer `payment.refunded` giữ nguyên hành vi. Phải bổ sung: xác minh event gắn đúng order và tín hiệu manual-review khi thu hồi vé đã check-in. **Điều kiện:** nếu owner không chấp nhận chính sách này thì phải bảo đảm vé đã refund không dùng được trước khi tắt consumer |
| — | — | D2, D3, D4, D6, D7, D8, D11, D13, D14, D15 (phần giá trị của D5) | Đã chốt 2026-10-02 xem dòng trên | — |

Khi một mục được chốt, ghi thêm một dòng ở đây và đổi trạng thái tương ứng trong bảng D1–D15 từ "Còn mở" sang "Đã chốt"; không sửa ngược các dòng lịch sử.

### PD-011: Offline check-in sau MVP

**Trạng thái:** Owner đã chấp nhận triển khai trong phạm vi remediation Cụm 7 ngày 2026-10-11; code hiện ở workspace, chưa triển khai lên môi trường.

Lịch sử Phase 9/MVP bên dưới vẫn đúng với readiness tại thời điểm đó. Amendment này cho phép offline bundle và đồng bộ trong remediation Cụm 7, không tự tạo go-live approval. Owner chấp nhận rằng vé bị thu hồi sau khi scanner tải bundle có thể vẫn được nhận offline cho tới khi thiết bị đồng bộ; cùng một vé được nhận offline ở nhiều cổng vẫn cần đối soát theo `ScannedAt` sớm nhất.

**Liên kết PD-010:** offline/LAN sync không phải mục D1–D15; đây là kết luận readiness đã có căn cứ nằm ngoài Phase 9 và được giữ nguyên ở PD-010.

### Các lựa chọn vận hành Cụm 7 — 2026-10-11

| Người chốt | Lựa chọn | Hiện thực hóa |
|---|---|---|
| Owner (đã xác nhận trong phiên làm việc) | Vé là bearer credential: người cầm QR được vào cổng; chuyển tiếp email/ảnh QR được xem là chuyển giao vé, không bắt buộc khớp tài khoản người mua. | Check-in xác minh chữ ký, trạng thái vé và assignment, không ràng buộc danh tính khách; runbook đã ghi rõ. |
| Owner (đã xác nhận trong phiên làm việc) | Cửa sổ giờ hợp lệ tại cổng tiếp tục lấy từ `ValidFrom`/`ValidUntil` của assignment; không thêm điều kiện theo giờ show. | Giữ nguyên kiểm tra assignment hiện hữu. |
| Owner (đã xác nhận trong phiên làm việc) | Chấp nhận giới hạn offline: revoke sau thời điểm tải bundle chưa tới thiết bị có thể chưa chặn lượt quét offline. | Sync/đối soát sau khi có mạng; màn hình scanner đánh dấu lượt offline là chờ đồng bộ. |
| Owner (đã xác nhận 2026-10-11) | Giữ `ScannedAt` hợp lệ sớm nhất làm winner khi đồng bộ nhiều lượt offline và chấp nhận đây là đối soát best-effort: timestamp do client cung cấp, không thể xác minh; thiết bị được phân công có thể chỉnh clock trong cửa sổ hợp lệ làm thay đổi winner và attribution cổng/staff. | Giữ quy tắc earliest-`ScannedAt`; server giới hạn timestamp theo bundle/assignment, trả `SCANNED_AT_UNVERIFIED`, lưu `SyncedAt` server-side và hướng dẫn scanner/Operations đối soát audit khi nghi ngờ chỉnh giờ. Đây là rủi ro integrity đã được chấp nhận trong thiết kế offline hiện tại. |

### PD-012: Undo check-in

**Trạng thái:** **Đã chốt 2026-10-02 (D2)** — không triển khai undo trong Phase 9; sửa scan nhầm qua quy trình hỗ trợ có audit, giữ lịch sử check-in. Nếu có nhu cầu sửa scan nhầm, phương án hiện tại là support thủ công có audit; workflow undo cần work package riêng, supervisor permission/step-up, reason, audit và giới hạn thời gian. Archive chỉ ghi undo “if approved”, chưa có policy hiện hành.

**Liên kết PD-010:** mục D2 (Undo check-in) trong PD-010 **đã chốt 2026-10-02** — câu "đề xuất không triển khai undo trong Phase 9" ở trên là đề xuất, không phải quyết định của owner.

### PD-008: Ma trận refund và mở lại inventory

**Trạng thái:** Còn mở. Các hành vi hiện có không thay thế quyết định policy.

Code hiện chỉ gửi refund bằng toàn bộ `PaymentAttempt.AmountMinor` của một attempt. Partial refund chưa được hỗ trợ. Vé đã check-in chặn refund nếu request không có `OverrideCheckedIn` và `OverrideReason`; khi override được dùng, hệ thống ghi audit. Inventory không tự mở lại theo refund hiện tại.

Owner cần chốt ma trận theo các yếu tố:

- Lý do: buyer request, organizer/event cancellation, system error, fraud/chargeback hoặc operational correction.
- Trạng thái event/show và ticket: trước/sau khi show bắt đầu, vé đã/ chưa check-in, GA hay reserved seating.
- Phạm vi tiền: giữ full-attempt-only hay cho partial refund; xử lý platform fee và provider fee, bên nào chịu phí.
- Vận hành: SLA hoàn tiền và manual review, điều kiện operator override sau check-in.
- Inventory: GA capacity/ghế có được mở lại không, theo sales window, waitlist/hold và price revision; cách bảo vệ khi refund và booking xảy ra đồng thời.

**Phương án:** (1) giữ full-attempt-only, không tự mở inventory, dùng guard/override hiện hành; (2) chốt policy riêng theo từng reason và trạng thái show/ticket trước khi mở rộng; (3) đưa refund sau check-in, fraud và trường hợp ngoài ma trận vào manual review.

**Đề xuất:** giữ giới hạn và guard hiện tại trong MVP; chưa thêm partial refund hoặc tự động mở lại inventory cho đến khi ma trận được duyệt. Đây là đề xuất kỹ thuật, chưa phải quyết định nghiệp vụ.

**Người quyết:** Product + Finance + Operations; Security/Admission/Ticketing tham vấn phần quyền override, audit và trạng thái vé.
**Hạn chốt:** Trước khi mở rộng refund policy hoặc bật reopen inventory tự động.

### PD-009: Quy mô và lịch pilot

Cần xác định:

- Organizer/event pilot.
- Ngày mở bán và ngày diễn ra.
- Tổng capacity và tỷ lệ GA/reserved.
- Expected concurrent viewers và peak booking RPS.
- Kênh payment VNPAY và sandbox/production onboarding deadline.
- Số cổng, scanner và điều kiện mạng check-in.
- SLA/support window trong ngày mở bán.

**Mặc định tạm thời:** Các số trong NFR là target thiết kế để benchmark, không phải cam kết.

**Owner cần chỉ định:** Product + Sales/Organizer + Engineering + Operations.
**Hạn chốt:** Trước capacity planning và production readiness review.

## Các chi tiết cần làm rõ từ quyết định đã chốt

- Auto-publish áp dụng cho organizer đã trusted hay cho mọi organizer qua risk rules?
- SLA hoàn tiền của `LateSuccessRefundPending` và ai chịu phí.
- VNPAY integration mode, webhook/IPN contract và reconciliation schedule.
