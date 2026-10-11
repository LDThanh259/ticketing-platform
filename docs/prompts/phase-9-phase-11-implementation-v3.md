# Chuỗi prompt triển khai Phase 9 (Ticketing + Admission) và Phase 11 FE — bản v3

Đây là prompt set và trạng thái bàn giao tại `develop` @ `6478255` (2026-10-02). Prompts triển khai 2–9, 11–16 đã chạy theo report local; **không chạy lại như một chuỗi implementation**. Bước kế tiếp là Prompt 1 để owner ratify/đổi các quyết định còn mở; sau đó xử lý sai lệch D15 nếu cần và tiến hành staging gates. Mọi evidence đang là local PostgreSQL 16, không phải staging/production.

## Thứ tự

| # | Task | Ghi chú |
|---|---|---|
| 1 | Owner ratify các quyết định còn mở | **Bước kế tiếp.** Dùng đề xuất cập nhật trong PD-010; ghi quyết định chỉ sau phản hồi owner |
| 2–9 | OpenAPI, Ticketing/Admission, check-in | **Đã triển khai local** theo report 2026-10-02; D15/D6/D11 và các quyết định khác vẫn cần owner ratify |
| 10 | Summary / undo | **Cố ý chưa làm**; D2/D3 mở, không thêm endpoint |
| 11 | Observability và hardening | **Đã triển khai local**; D13/chỉ số vận hành cần owner chốt, staging gate chưa chạy |
| 12–13 | Nghiệm thu local + report | **Đã hoàn tất theo report**; không đồng nghĩa staging/go-live |
| 14 | Bàn giao gate staging cho Ops/Security | Checklist đã có; mọi gate vẫn **CHƯA THỰC HIỆN** |
| 15–16 | FE-027 wallet, FE-028 scanner | **Đã triển khai local**; owner acceptance/D14 vẫn mở |
| 17 | FE-029 gate stats | **Cố ý hoãn** đến khi D3/API được duyệt |
| 18 | Merge | **Không thực hiện**; report 2026-10-02 nêu working tree dirty và blocker còn mở |

---

## QUY TẮC CHUNG (dán vào đầu mọi prompt)

```text
QUY TẮC CHUNG
- Repo: F:\Learn\ticketing-platform. Đọc AGENTS.md trước.
- Trước khi sửa: chạy `git status --short --branch`, xem diff. Giữ nguyên thay đổi chưa commit ngoài scope, đặc biệt poC/MapEditor. Không checkout/reset/stash đè thay đổi người khác.
- Không suy đoán quyết định owner. Chỉ coi là "đã chốt" khi SSOT (`docs/product/decision-backlog.md`, PD-010 hoặc PD được dẫn) ghi rõ giá trị, ngày và owner/nhóm duyệt. Đề xuất kỹ thuật không phải quyết định. Nếu thiếu quyết định: dừng phần phụ thuộc, nêu câu hỏi cụ thể + tác động; phần độc lập vẫn làm được.
- Không tạo contract/schema tạm rồi coi như đã duyệt.
- Kiểm thử: mỗi task chạy test liên quan tới phạm vi của nó theo AGENTS.md (`scripts/test.ps1` nếu repo yêu cầu; không tự viết test runner, không load nhiều assembly vào cùng process). Ghi nguyên văn command, exit code, kết quả. Test fail thì sửa trong phạm vi task; không sửa test để che lỗi.
- Không log/không trả raw QR token, signature, QR URL. Không đưa PII vào QR, event, log.
- Commit: sau khi task qua verification, stage từng file thuộc task (không `git add -A` nếu có file ngoài scope), commit theo convention repo. Không merge. Không commit nếu còn blocker của chính task.
- Không tuyên bố staging/production-ready từ local test.
- Kết thúc bằng: tóm tắt thay đổi, files đổi, commands + kết quả, blocker/quyết định còn mở, `git diff --check`, hash commit.
```

---

## Prompt 1 — Chốt quyết định còn mở với owner

```text
[QUY TẮC CHUNG]

Nhiệm vụ: đưa gói đề xuất trong mục "Gói đề xuất đóng các blocker còn mở" của PD-010 cho owner duyệt/phản bác; chỉ cập nhật SSOT sau khi owner trả lời. Implementation đã có ở `develop` @ `6478255`; đây là phê duyệt chính sách/acceptance, không phải yêu cầu triển khai lại. Không sửa production code, không chạy build/test.

Đã chốt, không hỏi lại: D1, D9, D10a, D10b, D12 và phần lõi D5 (ES256, key riêng, payload/TTL). D5 chỉ còn literal iss/aud, chu kỳ và quy tắc giữ public key cần Security chốt.

Xin owner trả lời từng mục còn mở D2, D3, D4, D5-subvalues, D6, D7, D8, D11, D13, D14, D15 theo dạng accept / reject / sửa. Nêu rõ những gì code đã làm để quyết định không bị hiểu nhầm là đề xuất trên giấy. Đặc biệt:
- D8 phải nêu đích danh provisioning owner và kênh/API, không chỉ chọn Option B.
- D6: code đang dùng `ITicketQrKeyProvider` để Admission lấy public key; duyệt phương án này hoặc yêu cầu config/JWKS khác.
- D11: code dùng Admission `check_ins` làm nguồn used, không có `CheckedIn` trên Ticket, wallet không hiện used; scan/revoke serialize qua ticket-row lock trong transaction. Duyệt ranh giới này hoặc nêu rõ read contract/state thay thế.
- D15: code hiện có consumer `payment.refunded` tự revoke vé. Consumer không truyền `skipTicketIds`, nên cũng revoke vé đã check-in; check-in history vẫn còn. Duyệt hoặc bác hành vi này, nêu rõ full/partial refund và refund-after-check-in. Không giả định có feature flag `Ticketing:RevokeOnRefund`.
- D5 phải ghi rõ key cũ còn được verifier chấp nhận đến khi token cuối cùng hết hạn; không loại key chỉ vì đã qua một vòng rotation.

Quy tắc SSOT: đề xuất không phải quyết định. Mỗi giá trị chỉ chuyển sang "đã chốt" khi có literal value + ngày + người/nhóm duyệt; thêm entry lịch sử. Giữ mục chưa trả lời là `[ĐỂ MỞ]`, cập nhật task bị chặn chính xác và không mở lại D1/D9/D10/D12.

Kết thúc bằng bảng đã chốt/còn mở, owner response còn thiếu, và prompt nào mở khóa được. Không tạo commit nếu chưa có owner response mới.
```

## Prompt 1B — Đối chiếu D15 sau khi owner quyết định

```text
[QUY TẮC CHUNG]

Nhiệm vụ: đối chiếu runtime D15 với quyết định Product/Finance vừa được ghi trong SSOT. Đọc report 2026-10-02 và xác minh source producer/consumer `payment.refunded`, `TicketRevoker`, check-in lock/transaction và các test hiện có. Không xem report hoặc commit message là thay thế cho kiểm tra source.

Code hiện đang auto-revoke theo `payment.refunded`; consumer không gửi `skipTicketIds`, vì vậy vé đã check-in cũng bị revoke. Không có `Ticketing:RevokeOnRefund` theo bằng chứng hiện tại. Bắt đầu bằng báo cáo chính xác event semantics (full/partial, xác minh, target order, retry/order), behavior với vé đã check-in, tác động tới tokenVersion và điểm serialization.

Chỉ sửa code khi D15 đã có giá trị + ngày + owner trong SSOT:
- Nếu owner ratify auto-revoke: giữ hoặc chỉnh consumer đúng policy đã duyệt; bảo toàn lịch sử Accepted; thêm test cho refund-after-check-in, event replay/retry và scan/revoke race bằng đường thật.
- Nếu owner bác auto-revoke: thiết kế thay đổi disable/removal cùng quy trình bảo đảm vé đã refund không còn được sử dụng; trình ảnh hưởng refund đã xử lý trước đó. Không chỉ thêm cờ tắt mặc định hoặc để vé refund tiếp tục hợp lệ.

Không đổi chính sách ngoài D15. Chạy suite backend qua `scripts/test.ps1` theo AGENTS.md nếu có đổi code; ghi command/kết quả, `git diff --check`, files và blocker. Không chạy staging/production, không merge.
```

---

## Prompt 2 — OPENAPI-BASEPATH-001

```text
[QUY TẮC CHUNG]

Nhiệm vụ: OPENAPI-BASEPATH-001. Không triển khai Admission API.
Trạng thái: D12 đã chốt và Prompt 2 đã hoàn thành. Check-in operation phải theo D1; phần `security`/CSRF của scanner chỉ theo D4 đã được owner duyệt. Không đổi runtime routes.

Khảo sát: docs/api/openapi.yaml; script generator trong production/frontend/package.json; route declarations backend của Catalog, Inventory, MapDefinition, Booking, Payment, Ticketing (Controllers [Route], MapGroup, minimal endpoints); mọi operation trong spec.

Công việc:
1. Lập inventory từng operation: method, path, server/base path, route runtime thực tế (đọc từ source, không suy từ tên), auth scheme, operationId.
2. Giữ route runtime và áp mapping đã chốt D12. Với check-in, thêm spec theo D1; không tự quyết auth/CSRF khi D4 chưa được owner chốt.
3. Rà auth: bearer vs sessionCookie theo từng operation; CSRF chỉ gắn cho unsafe operation dùng cookie; không gắn CSRF vào operation bearer; sửa mô tả global bearer mâu thuẫn.
4. Rà $ref Idempotency-Key: mô tả hiện chỉ đúng cho Booking, không để nó làm nguồn sự thật cho check-in.
5. Chạy `npm run generate:api` để cập nhật api.generated.ts (không sửa tay); rà diff generated và call sites bị ảnh hưởng.
6. Chạy generator lần hai và xác minh lần chạy thứ hai không làm thay đổi generated output; chạy typecheck chính thức.

Khảo sát route source cho toàn bộ modules xuất hiện trong OpenAPI, gồm Identity/Session, Ticketing.Api controllers (ví dụ Outbox), Catalog, Inventory, MapDefinition, Booking, Payment và Ticketing. Không bỏ qua operation chỉ vì không thuộc danh sách feature chính.

Generator: package `check:api` chạy generate rồi `git diff --exit-code` đối chiếu working tree với HEAD; expected generated diff sẽ làm lệnh non-zero trước commit. Không coi đó là lỗi generator. Sau khi commit file generated trong task, có thể chạy `npm run check:api` như post-commit gate; trước commit dùng lần generate thứ hai + diff không đổi và typecheck làm bằng chứng.

Nếu D12 còn mở: kết thúc bằng inventory read-only, các operation bị chặn và câu hỏi owner; không sửa file/commit.
Nếu D12 đã chốt: kết thúc bằng bảng route mapping trước/sau cho mọi operation, files đổi, kết quả verification, operation không xác minh được, quyết định còn mở.
```

---

## Prompt 3 — TICKETING-001 seat/section snapshot (cập nhật sau triển khai)

```text
[QUY TẮC CHUNG]

Trạng thái tại 2026-10-01: phần schema, allocation Booking và ghi snapshot trong Ticketing issuer đã được triển khai và kiểm chứng local. Đây là prompt tiếp tục/đóng việc, KHÔNG chạy lại implementation đã có.

Quyết định đã có:
- D9: vé reserved snapshot `InventoryUnitId`, `SeatLabel`, `SectionId`, `MapVersionId`; vé GA để null; ghế không nằm trong QR.
- D10a: chọn phương án (b). Booking sở hữu allocation bền vững, nhận metadata qua contract Inventory/Catalog, snapshot cùng transaction tạo order; Ticketing chỉ đọc allocation qua Booking contract và copy snapshot. Không đọc DbContext nội bộ module khác, không suy ordinal bằng cách sắp xếp ID.

Evidence implementation hiện có:
- Ticketing migration `20260930163229_AddTicketSeatSnapshot` thêm 4 cột nullable và filtered unique index.
- Booking migration `20261001155110_AddOrderItemSeatAllocation` thêm `SelectionOrdinal` và bảng allocation với metadata snapshot.
- `CreateOrderHandler` từ chối trước khi ghi order nếu metadata reserved bắt buộc bị thiếu.
- `TicketIssuer` copy allocation đã snapshot. Theo contract D10a, không có allocation row nghĩa là GA và 4 trường ghế giữ null; nếu có allocation nhưng số lượng khác `Quantity` thì issuer dừng. Booking phải bảo đảm order reserved có allocation đầy đủ trước khi phát hành.
- Quyết định, schema, allocation, contract, issuer, tests và docs liên quan đã được commit: `3196964`, `be55492`, `0876d65`, `cec08e2`, `2e72dfb`, `67716fe`, `74d1545`, `e69c684`, `02c23e1`, `c672b7f`, `944f46c`, `3f88565`.

Nhiệm vụ:
1. Đọc source, migration, test, PD-010 và report TICKETING-001; xác minh các commit/evidence trên hiện diện và nhất quán. Không dựa riêng vào đoạn trạng thái này nếu source khác.
2. Chỉ cập nhật report/decision backlog nếu còn thiếu hoặc lệch; ghi rõ evidence mới là local PostgreSQL 16, chưa phải staging/production.
3. Đánh dấu phần write-side của TICKETING-001/Prompt 3 hoàn tất khi evidence khớp. Không tuyên bố check-in đã đọc/hiển thị ghế: contract D1 đã chốt, implementation thuộc Prompt 9 và còn chờ D4/D6/D8/D11 cùng các prompt tiền đề.
4. Nếu phát hiện sai khác, dừng tại sai khác cụ thể và báo cáo; không tự làm lại migration, issuer, API hay mở rộng sang Admission/FE.

Không tạo migration mới hoặc sửa migration đã áp dụng ở môi trường dùng chung. Không drop `ticketing_dev` hay DB người dùng; chỉ dùng DB scratch có tên riêng cho rehearsal đã được yêu cầu. Không rollback migration có thể chứa allocation/snapshot thật: `Down` xóa dữ liệu ở các bảng/cột mới.

Backend tests đã được báo cáo xanh; không rerun nếu không được yêu cầu. Nếu cần chạy lại, tuân thủ AGENTS.md: dùng `scripts/test.ps1`, một process cho mỗi test suite.

D5/D6 (QR/key), D4 (scanner auth), D8 (staff assignment), D11 (used/revoke race) không chặn write-side snapshot này. Không đưa ghế vào QR. Prompt 9 phải dùng response D1 đã chốt; phần implementation vẫn phụ thuộc D4/D6/D8/D11 và Prompts 4–8.
```

---

## Prompt 4 — TICKETING-003: refund/revocation

```text
[QUY TẮC CHUNG]

Nhiệm vụ: audit và, chỉ khi cần theo D15 đã duyệt, chỉnh TICKETING-003 hiện có. Đây không phải triển khai consumer mới: report 2026-10-02 ghi nhận `payment.refunded` consumer đã tự revoke ở `develop` @ `6478255`.

Trước tiên đối chiếu source thật: producer/event semantics; consumer idempotency/retry; order/refund target; `TicketRevoker`; cách consumer truyền `skipTicketIds` (hiện report nói không truyền nên mọi vé trong order, kể cả đã check-in, đều bị revoke); ticket row lock dùng chung với Admission; audit và check-in history. Báo cáo evidence và sai khác với quyết định owner trước khi sửa.

Điều kiện: D15 phải có giá trị + ngày + owner trong SSOT. Nếu chưa có, chỉ audit/report, không đổi policy/code. Khi đã duyệt:
1. Auto-revoke: thực thi đúng full/partial refund policy đã duyệt; không để replay/retry hồi sinh vé hoặc revoke nhầm order.
2. Refund sau check-in: giữ nguyên check-in Accepted và audit history; thực thi lựa chọn owner về revoke token cho lần dùng sau và manual review.
3. Revoke tăng `TokenVersion` và cập nhật status atomically/idempotently; scan và revoke dùng cùng serialization point.
4. Không thêm giả định `Ticketing:RevokeOnRefund`; feature flag không thay quyết định hay quy trình bảo đảm vé refunded bị vô hiệu hóa.
5. Cập nhật OpenAPI/docs/runbook/gates chỉ khi policy làm đổi behavior hoặc contract.

Nếu owner bác auto-revoke, đề xuất rollout có kiểm soát và xử lý các refund đã consume trước khi thay đổi; không âm thầm bỏ consumer để vé refunded tiếp tục hợp lệ.

Verification khi đổi code: chạy đúng suite qua `scripts/test.ps1` theo AGENTS.md; bao phủ approved refund semantics, event replay/retry, refund-after-check-in, preservation of Accepted history, scan/revoke race dùng integration path thật. Không sửa Payment ngoài tích hợp cần thiết; ghi command, kết quả, diff-check và blocker. Không merge/staging.
```

---

## Prompt 5 — TICKETING-002: QR signer và API vé của tôi

```text
[QUY TẮC CHUNG]

Nhiệm vụ: TICKETING-002.
Điều kiện: Prompt 3 write-side xong; D5 đã chốt đủ literal `iss`/`aud`, rotation và key-retention overlap; D7 đã chốt; Prompt 4 đã chốt state/revoke behavior. D4 là staff scanner auth, không chặn attendee wallet; dùng session/auth pattern hiện có cho `GET /me/tickets`. D6 chỉ chặn verifier ở Prompt 6, không chặn signer riêng của Ticketing.

Khảo sát: Ticket, issuer, TicketQueries, status/revocation/tokenVersion, routes Ticketing, ICurrentUserContext, session/BFF patterns của Identity, pattern key rotation hiện có (Identity signing cert chỉ để tham khảo, không dùng chung key với QR).

Triển khai:
1. QR signer chỉ nằm trong Ticketing; private key không sang Admission hay client.
2. Payload đúng D5, không PII/order/payment/bí mật.
3. Phát QR đúng D7 (sinh theo yêu cầu; không lưu raw token trong DB/cache/log).
4. `kid`, expiry, `iss`/`aud`, ràng buộc ticket/show theo D5; verifier key retention tuân policy đã duyệt, không xóa key còn token chưa hết hạn.
5. API vé của tôi lấy actor từ auth context server-side, không nhận actor ID từ client.
6. Kiểm tra trạng thái revoked hiện tại theo D15. Theo đề xuất D11, wallet Phase 9 không hiển thị `used`; không suy diễn used từ `Ticketing.Ticket.Status`.
7. Cấu hình key qua secret/config, không hardcode; thêm health/validation lúc khởi động khi thiếu key.
8. Cập nhật OpenAPI operation vé/QR và regenerate client nếu route đổi.

Tests: vé của actor / không của actor; QR hợp lệ, hết hạn, sai chữ ký, unknown kid; rotation qua nhiều key còn token chưa hết hạn; vé revoked; không leak PII/token qua payload, API, log.
Ghi migration/schema impact (nếu có).
```

---

## Prompt 6 — Hợp đồng liên module Ticketing ↔ Admission

```text
[QUY TẮC CHUNG]

Nhiệm vụ: định nghĩa và triển khai ranh giới module để Admission dùng dữ liệu Ticketing mà không truy cập repository/DbContext nội bộ của Ticketing. Chưa triển khai endpoint check-in.
Điều kiện: D5 values, D6, D10b, D11 đã được owner chốt; Prompt 4 đã xác định manual/automatic revoke state contract. Nếu D11 shared transaction/lock không khả thi, dừng trước code và trình rủi ro owner; không tự chọn eventual consistency.

Khảo sát: Ticketing.Contracts hoặc pattern contract giữa các module hiện có; Ticketing.Admission project; bootstrap/DI của các module; kiến trúc/test kiến trúc (nếu có).

Triển khai:
1. Verifier QR: theo D6 đã duyệt. Runtime hiện dùng `ITicketQrKeyProvider`; nếu owner duyệt contract này, tiếp tục lấy public key theo `kid` qua contract. Admission chỉ nhận PUBLIC key, từ chối unknown `kid`, fail-closed nếu không xác minh được; không được nhận private key. Không tự chuyển sang config/JWKS.
2. Đọc trạng thái vé qua public module contract tối thiểu: ticketId, showId, status, tokenVersion và seat/section chỉ theo D9. Không để Admission đọc repository/DbContext nội bộ Ticketing; không trả PII.
3. D11 phải thành cơ chế thực thi được, không chỉ mô tả: contract Ticketing tham gia shared `ICrossModuleUnitOfWork`, acquire lock/conditional validation cho ticket status+tokenVersion trước khi Admission ghi check-in; Ticketing revoke phải dùng cùng serialization point. Ghi rõ transaction boundary, lock ordering, rollback và deadlock/retry behavior. Nếu kiến trúc hiện tại không hỗ trợ, dừng để owner chọn eventual consistency có rủi ro được chấp nhận.
4. Theo đề xuất D11, attendee wallet không hiển thị `used` trong Phase 9; không tạo dependency Admission → Ticketing → Admission.
5. Đăng ký DI đúng, không tạo phụ thuộc vòng; thêm/cập nhật architecture test nếu repo có.
6. Tài liệu hóa contract trong docs/module-admission/02-ky-thuat.md và docs/module-ticketing/02-ky-thuat.md.

Tests: verifier chọn đúng key theo kid, từ chối unknown/revoked kid; reader trả đúng trạng thái; Admission không tham chiếu type nội bộ Ticketing (architecture test nếu có).
```

---

## Prompt 7 — Admission persistence + assignment

```text
[QUY TẮC CHUNG]

Nhiệm vụ: persistence/schema cho ADMISSION-001..003 theo D1, D8, D10, D11.
Điều kiện: D1 và D10b đã chốt. D8 Option B + Operations provisioning path phải được duyệt trước khi tạo assignment schema. D13 retention phải được duyệt trước khi tạo cleanup job; nếu D13 còn mở, có thể làm check-in/idempotency base schema với `CreatedAt` nhưng không xóa records và chỉ khi owner chấp thuận giữ vô thời hạn. Không dùng D12 làm lý do đổi route runtime; không tạo schema assignment/retention theo giả định.

Khảo sát: Ticketing.Admission hiện tại, BootstrapPersistenceAsync (thứ tự migration trong Program.cs), TicketingDbContext và pattern ExcludeFromMigrations() cho FK liên module, conventions/snapshot migration, thiết lập test PostgreSQL.

Triển khai:
1. AdmissionDbContext, entity, configuration theo kiến trúc hiện có.
2. check_ins: fields tối thiểu theo D1. FK tới tickets nếu D10 chọn; mô hình Ticketing principal bằng ExcludeFromMigrations(); migration Admission KHÔNG tạo lại bảng Ticketing.
3. DB unique constraint: mỗi ticket tối đa một check-in Accepted (partial unique index nếu schema lưu cả scan bị từ chối). Chốt riêng việc lưu attempt bị từ chối và retention/audit của chúng.
4. Bảng idempotency riêng của Admission (không tái dùng Booking store), scope/fingerprint theo D1; unique constraint, response replay và in-progress state/Retry-After. Cleanup/retention chỉ theo D13 đã duyệt.
5. Nếu D8 Option B được duyệt: bảng assignment `(staffId, showId, gateId, permission, validFrom, validUntil, revokedAt, grantedBy)`; section scope chỉ khi owner duyệt và domain cần. Index cho staff+show+gate. Đặt trong migration Admission sau `check_ins`; API provisioning nội bộ riêng task theo D8, không thêm FE.
6. Transaction: idempotency record + check-in write cùng transaction, không trạng thái nửa vời.
7. Chèn Admission ngay sau Ticketing trong thứ tự bootstrap hiện hành, giữ nguyên thứ tự các module khác; rollback Admission trước Ticketing. Không tháo schema có dữ liệu production.
8. Không thêm offline queue/window/config. Không thêm seat fields nếu D9 chưa duyệt.

Tests (PostgreSQL): apply migration từng bước và upgrade có dữ liệu cũ; FK/unique/atomic idempotency. Rehearsal rollback dùng DB scratch/disposable; kiểm tra riêng rằng rollback destructive bị chặn hoặc yêu cầu roll-forward khi còn vé/check-in, không xóa dữ liệu production.
Ghi rollback limitations (không drop bảng có vé/check-in phát hành; ưu tiên binary rollback giữ schema hoặc roll-forward).
```

---

## Prompt 8 — Staff authorization

```text
[QUY TẮC CHUNG]

Nhiệm vụ: authorization cho staff check-in theo D4, D8.
Điều kiện: D4, D8 (kể cả Operations provisioning owner, kênh cấp/revoke và scope), D13 SLA thu hồi đã chốt; Prompt 7 xong nếu dùng bảng assignment. org_staff KHÔNG được coi là quyền check-in.

Triển khai theo lựa chọn đã chốt:
1. Permission names và role grants theo SeedCatalog conventions (ví dụ checkin.execute); cập nhật seed.
2. Enforce ở endpoint/application service.
3. Mỗi request kiểm tra server-side: actor ↔ organization/show/gate/section. Theo đề xuất D8, assignment là `(staff, show, gate)`; không tin showId/gateId từ client trước khi kiểm tra assignment và resource ownership.
4. Thu hồi có hiệu lực ở request kế tiếp theo SLA D13; không dựa vào claim assignment cũ.
5. Audit grant/revoke theo policy. Nếu provisioning giao module khác thì không tự tạo API quản trị ngoài scope; nếu giao Admission thì cung cấp API tối thiểu đã duyệt.
6. Không lộ sự tồn tại show/gate ngoài scope: 403/404 theo contract.
7. CSRF/CORS/cookie theo D4.

Tests: không có permission; cùng organization nhưng chưa gán show; sai gate/section; assignment bị revoke (hiệu lực ngay); cross-organization; stale claim theo policy; leo thang quyền admin có audit.
Cập nhật docs permission/assignment.
```

---

## Prompt 9 — Admission check-in API và idempotency

```text
[QUY TẮC CHUNG]

Nhiệm vụ: ADMISSION-002 online check-in theo D1..D11.
Điều kiện: Prompt 2, 4, 5, 6, 7, 8 xong; D1/D9/D10b đã chốt; D4/D5 values/D6/D8/D11 đã được owner chốt; D13 đã chốt mọi behavior schema/cleanup/rate-limit mà endpoint cần. Không tự chọn giữa contract A/B/C. Route/body/idempotency/error lấy đúng D1 và khớp OpenAPI sau Prompt 2.

Triển khai:
1. Endpoint nhận đúng schema D1, auth theo D4 (CSRF nếu cookie).
2. Xác minh QR qua verifier ở Prompt 6: chữ ký, exp, iss/aud, kid, ràng buộc ticket/show.
3. Kiểm tra staff permission + assignment scope TRƯỚC khi ghi.
4. Đọc trạng thái vé authoritative qua contract Prompt 6; từ chối revoked/invalid/tokenVersion lỗi thời.
5. Ghi snapshot ghế (`seatLabel`, `sectionId`) từ ticket theo D9/D1 trong response Accepted; giữ null với vé cũ không có snapshot, không suy ra GA/reserved chỉ từ null. QR vẫn không chứa ghế.
6. Ghi check-in atomic cùng idempotency record và unique constraint; serialize revoke/scan theo cơ chế D11.
7. Cùng key + cùng payload → trả response gốc. Cùng key + payload khác → 409 `IDEMPOTENCY_KEY_REUSED`. Khác key nhưng vé đã Accepted → AlreadyUsed (kèm `firstCheckedInAt`, không PII). Retry sau timeout không tạo kết quả hai nghĩa.
8. Không dùng Idempotency-Key/mô tả của Booking.
9. Theo đề xuất D2, không tạo endpoint undo Phase 9. Không offline mode. Không log raw QR.
10. Cập nhật OpenAPI operation check-in, regenerate client, docs.

Tests: Accepted; invalid/expired/wrong-show/revoked; AlreadyUsed; replay cùng key và cùng key khác payload; actor không được gán show/gate; 100 scan đồng thời trên PostgreSQL chỉ một Accepted; revoke xen giữa scan theo serialization contract D11; không log token. Test race phải dùng Ticketing revoke path thật, không chỉ mock reader.
```

---

## Prompt 10 — Summary và undo (nếu được duyệt)

```text
[QUY TẮC CHUNG]

Nhiệm vụ: ADMISSION-003 summary và/hoặc undo. Không tự thêm vì archive có endpoint lịch sử.
- Theo đề xuất D2/D3: Phase 9 không có endpoint undo hoặc summary. Nếu owner duyệt đề xuất này, đóng Prompt 10 bằng docs/SSOT update; không tạo endpoint.
- Nếu owner chọn khác: triển khai đúng scope/permission/fields/retention đã ghi chốt; quyết định chưa ghi SSOT thì không code phần đó.

Nếu summary được duyệt: chỉ trả aggregate/fields đã duyệt; enforce scope show/gate; không PII hay dữ liệu scan thừa; nêu rõ consistency/refresh và timezone. Tests: unauthorized, cross-show, cross-gate, độ chính xác aggregate.

Nếu undo được duyệt: chỉ role/permission đã duyệt; điều kiện trạng thái/thời gian và step-up theo policy; lưu actor, timestamp, reason, audit; xử lý race undo vs scan mới bằng transaction/concurrency; không xóa lịch sử check-in (lưu state transition). Tests: sai quyền, vé không undo được, race, undo lặp, audit.

Cập nhật OpenAPI, regenerate client, API tests, docs.
```

---

## Prompt 11 — Observability và hardening

```text
[QUY TẮC CHUNG]

Nhiệm vụ: hạng mục vận hành mà readiness report liệt kê là go-live gate. Không đổi contract nghiệp vụ.
Điều kiện: Prompt 9 xong. D13 phải chốt rate-limit threshold, retention và SLA trước khi bật limiter/cleanup. Phần log redaction/metrics không mang policy và có thể làm độc lập nếu có yêu cầu task.

Triển khai:
1. Rate limit endpoint check-in theo D13 (staff/gate/IP); trả lỗi ổn định, không lộ chi tiết.
2. Metrics: số scan theo kết quả (Accepted/AlreadyUsed/Revoked/Invalid...), độ trễ, idempotency replay/conflict, lỗi verifier/key, thất bại authorization. Cardinality có kiểm soát, không gắn ticketId/token làm label.
3. Structured log + redaction: không token, signature, QR URL, PII.
4. Audit: check-in, grant/revoke assignment, (undo nếu có) — actor, thời điểm, scope.
5. Alert đề xuất (ngưỡng ghi trong runbook, do Ops duyệt): tăng InvalidToken bất thường, lỗi key/verifier, độ trễ, rate limit hit.
6. Job/policy dọn idempotency record theo retention D13.
7. Runbook docs/module-admission/: xử lý quét nhầm (không undo → quy trình support thủ công có audit), thu hồi staff, rotation/revoke key, sự cố scanner.

Tests: rate limit; redaction (test không lộ token trong log); metric emitted; retention job không xóa record còn hiệu lực.
```

---

## Prompt 12 — Nghiệm thu local Phase 9

```text
[QUY TẮC CHUNG]

Nhiệm vụ: kiểm tra acceptance local sau khi các task triển khai xong. KHÔNG thêm feature, KHÔNG sửa code; nếu fail, báo lỗi và file liên quan.

Chạy build và từng backend test suite riêng theo `AGENTS.md`; mọi backend test phải qua `scripts/test.ps1` (một process cho mỗi suite, không gom assemblies):
1. dotnet build production/backend/src/Ticketing.Api/Ticketing.Api.csproj --nologo -v q -m:1 -nodeReuse:false
2. `scripts/test.ps1` cho từng Admission domain/application/integration project
3. `scripts/test.ps1` cho từng Ticketing project/suite: QR, issuance, ownership, revoke, seat snapshot
4. `scripts/test.ps1` cho API tests nếu route/auth/contract đổi
5. PostgreSQL concurrency + migration tests, mỗi suite một process
6. git diff --check

Acceptance:
- 100 scanner online cùng quét một vé → đúng một Accepted.
- Cùng Idempotency-Key retry → kết quả ổn định; khác key → AlreadyUsed.
- Sai show/gate/section hoặc assignment bị thu hồi → từ chối.
- QR invalid/expired/revoked/unknown kid → từ chối; key rotation overlap hoạt động.
- Snapshot ghế/section đúng D9.
- Summary/undo chỉ kiểm khi có trong contract được duyệt.
- Rate limit, redaction, metrics hoạt động (Prompt 11).
- Migration theo bootstrap hiện tại (Booking → Payment → Ticketing → Admission) apply trên PostgreSQL; rollback ngược chỉ trên DB scratch/disposable. Có dữ liệu nghiệp vụ thì xác nhận guard/roll-forward, không yêu cầu xóa dữ liệu.

Ghi nguyên văn command, exit code, thời gian, kết quả. Không tuyên bố đạt staging gate từ local test.
```

---

## Prompt 13 — Docs và report Phase 9

```text
[QUY TẮC CHUNG]

Nhiệm vụ: cập nhật SSOT/report sau khi implementation và local verification xong. Không sửa production code, không chạy test.

Đối chiếu code/test thật với: docs/00-tong-quan/ke-hoach-trien-khai-toan-project.md, goi-viec.md, docs/module-admission/*, docs/module-ticketing/*, docs/product/decision-backlog.md, docs/reports/2026-09-30-phase-9-admission-readiness.md.

Tạo report implementation theo naming convention: branch/commit; trạng thái từng requirement TICKETING/ADMISSION; files BE/API/persistence/OpenAPI đổi; quyết định D1..D15 (link SSOT); migration/bootstrap order/rollback limitations; command + kết quả test thật; blocker local; gate staging/go-live; rủi ro còn lại; rollback plan.

Quy tắc: chỉ đánh dấu pass nếu có code + test evidence; không xóa readiness report, chỉ liên kết; không đánh dấu Phase 9 "complete" khi staging/rollback gates chưa đạt; không gọi production-ready khi thiếu staging, rehearsal rollback và go-live approval; FRONTEND-027..029 vẫn Phase 11, chỉ "approved" nếu D14 duyệt.
```

---

## Prompt 14 — Bàn giao gate staging cho Ops/Security

```text
[QUY TẮC CHUNG]

Nhiệm vụ: soạn tài liệu bàn giao cho Ops/Security/Product vì agent không tự thực hiện được các gate này. Không chạy staging/production.

Tạo docs/reports/<ngày>-phase-9-staging-gates.md gồm checklist có người phụ trách, điều kiện đạt, cách thu thập evidence, trạng thái (mặc định "chưa thực hiện"):
1. Parity spec/runtime và diff client OpenAPI đã review.
2. Owner approval: API, staff scope, QR key policy, seat schema.
3. Rehearsal migration PostgreSQL staging: Booking → Ticketing → Admission, rollback ngược; kiểm dữ liệu, N-1 compatibility, backup/restore.
4. Hai replica + 100 scanner đồng thời: đúng một Accepted; replay cùng key ổn định; khác key → AlreadyUsed.
5. Key rotation overlap, revoke key, QR invalid/expired/wrong-show, redaction token.
6. Auth/CSRF/cross-show denial trên staging.
7. Provisioning/thu hồi assignment, audit, rate limit, metrics/alerts, runbook, phản hồi support.
8. Consumer payment.refunded / revoke path.
9. Staging smoke/canary; phê duyệt Product, Security, Operations.

Không đánh dấu mục nào đạt.
```

---

## Prompt 15 — FRONTEND-027: ví vé và QR

```text
[QUY TẮC CHUNG]

Nhiệm vụ: FRONTEND-027 (Phase 11).
Điều kiện: D14 duyệt 027; TICKETING-002, attendee auth và backend test evidence hoàn tất; client generate từ OpenAPI đã kiểm. Theo đề xuất D11, wallet Phase 9/11 không có trạng thái `used`; đừng thêm dependency Admission read chỉ để hiển thị trạng thái đó.

Khảo sát conventions frontend: routes, component, API client/query/cache, auth/session, UI, localization, accessibility, test.

Triển khai:
1. Danh sách/chi tiết vé của actor hiện tại (không truyền actor ID từ client).
2. Hiển thị event/show, trạng thái, QR theo response API thật; không hiển thị `used` trừ khi owner sửa D11 và API contract cung cấp field đó; không suy diễn từ state cục bộ.
3. Lấy QR theo D7; không lưu raw QR vào URL, analytics, log, cache bền vững.
4. Trạng thái: loading, empty, revoked/expired, unauthorized, lỗi server/mạng; không tự thêm `used` khi API không trả.
5. Client không tự kết luận vé hợp lệ.
6. Responsive, accessibility, localization.
7. API không tương thích → báo blocker, không tự sửa contract.

Tests: load thành công; empty; unauthorized; lỗi API/retry; revoked/expired; QR không lộ qua URL/log/cache.
Chạy lint/typecheck/test/build frontend. Không sửa backend.
```

---

## Prompt 16 — FRONTEND-028: staff scanner

```text
[QUY TẮC CHUNG]

Nhiệm vụ: FRONTEND-028.
Điều kiện: D14 duyệt 028; check-in API, QR, staff auth, assignment hoàn tất và test pass; generated types khớp contract.

Triển khai:
1. Quét/nhập QR, gửi token tới API; client không tự xác thực chữ ký/trạng thái để quyết định Accepted.
2. Auth theo D4 (cookie+CSRF hoặc bearer); không thêm workaround ngoài contract.
3. Chọn show/gate chỉ trong phạm vi staff được gán.
4. Hiển thị rõ: Accepted, AlreadyUsed, InvalidToken, Expired, Revoked, WrongShow/Gate, Unauthorized, "chưa xác nhận" khi mạng lỗi.
5. Retry sau timeout giữ nguyên Idempotency-Key của cùng một lần quét; lần quét mới sinh key mới.
6. Online-only: không queue offline; không hiện Accepted khi server chưa xác nhận.
7. Không giữ raw QR lâu hơn cần thiết; không log token.
8. Loading, chống quét trùng liên tiếp, lỗi quyền camera/thiết bị.
9. Accessibility, responsive, localization.

Tests: Accepted; AlreadyUsed; invalid/expired/revoked/sai scope; retry giữ key; timeout không hiện Accepted giả; staff bị thu hồi; lỗi camera.
Chạy lint/typecheck/test/build frontend. Không sửa backend.
```

---

## Prompt 17 — FRONTEND-029: gate stats (nếu được duyệt)

```text
[QUY TẮC CHUNG]

Nhiệm vụ: FRONTEND-029. Chỉ làm khi D3 và D14 duyệt và API ADMISSION-003 đã tồn tại; nếu không, dừng và báo dependency, không tạo UI mock.

Triển khai: chỉ hiển thị aggregate API trả về trong show/gate scope actor được xem; không truy vấn bản ghi check-in/PII; nêu thời điểm cập nhật và trạng thái stale theo contract; xử lý loading/empty/forbidden/lỗi/retry; không suy số liệu từ state cục bộ của scanner.
Tests: aggregate đúng; scope show/gate; forbidden; empty/error/stale refresh.
Chạy lint/typecheck/test/build frontend. Không sửa API.
```

---

## Prompt 18 — Merge (chỉ khi được yêu cầu rõ)

```text
[QUY TẮC CHUNG]

Nhiệm vụ: merge các commit đã có. Không merge nếu còn blocker hoặc verification bắt buộc chưa đạt.

1. Kiểm tra branch, base, git status --short --branch, git log của các commit task, git diff --stat, git diff --check.
2. Xem lại từng commit: chỉ file thuộc task/phase; báo file ngoài scope.
3. Bảo toàn dirty files, đặc biệt poC/MapEditor.
4. So report với code và test evidence; sửa report nếu overclaim.
5. Test bắt buộc chưa pass hoặc quyết định owner còn thiếu cho phần được merge → dừng, nêu blocker.
6. Merge vào develop chỉ khi develop/base sạch và không có conflict ngoài khả năng xử lý an toàn. Conflict → dừng, không bỏ thay đổi của người khác.
7. Sau merge: xác nhận hash và working tree. Không tuyên bố staging/go-live hoàn tất nếu thiếu evidence thực tế.

Báo: branch, commit, files, tests, phần còn lại, trạng thái merge.
```
