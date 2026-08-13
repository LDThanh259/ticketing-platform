# Sprint 00 Code Review

## Executive summary

Kết luận: **FAIL** cho mức sẵn sàng Sprint 1/pilot.

Sprint 0 đã tạo được các spike hữu ích cho PostgreSQL booking concurrency, Keycloak/JWT, React/Konva và phần ký/verify cơ bản của VNPAY. Theo bằng chứng người dùng cung cấp, test project booking concurrency đã chạy thành công `14/14` test trên PostgreSQL 16.3. Tuy vậy, production scaffold hiện chỉ là tài liệu placeholder, chưa có production backend/frontend/tests thực sự, và nhiều acceptance criteria của Sprint 0 chưa có artifact benchmark hoặc fixture được commit để chứng minh.

Blocker chính:

- Chưa có ASP.NET Core API production, React SPA production, production tests, migrations, health checks, auth middleware, CORS, Problem Details, logging, outbox/inbox hoặc cấu hình an toàn cho deployment.
- VNPAY spike có validate signature nhưng chưa triển khai authoritative payment state transition, kiểm tra amount/currency/order, lưu dedup duplicate IPN, reconciliation hoặc refund workflow.
- Keycloak/JWT spike còn mang tính development-only, chưa explicit signing-key validation và chưa chứng minh hành vi `401`/`403`/logout/revoke.
- React/Konva spike chỉ render 2.200 seats, thiếu benchmark 1k/10k/50k, route lazy loading, protected routes, typed API client, accessible alternative và keyboard/focus behavior.
- Booking concurrency spike có pattern SQL tốt và test pass, nhưng vẫn thiếu bounded retry, expiry worker, DB lock/wait metrics, connection usage và benchmark result artifact được commit.

## Scope and commit/version reviewed

- Repository: `F:\Learn\ticketing-platform`
- Commit reviewed: `e510a39`
- Trạng thái local quan sát trước review: `poC/MapEditor` đang modified; `spikes/keycloak-auth/Properties/` và `spikes/vnpay/Properties/` đang untracked. Các thay đổi có sẵn này không bị revert.
- Phạm vi review:
  - `spikes/booking-concurrency/`
  - `spikes/keycloak-auth/`
  - `spikes/react-map/`
  - `spikes/vnpay/`
  - `production/backend/`
  - `production/frontend/`
  - `production/tests/`
  - `docs/`
  - `infra/docker/`
  - `infra/keycloak/`

## Commands and tests executed

Lệnh static/code inspection:

- `Get-Content` với file yêu cầu đính kèm.
- `Get-ChildItem -Force`
- `Get-ChildItem -Recurse -File`
- `git status --short`
- `git rev-parse --short HEAD`
- `Select-String` trong `production`, `spikes`, `infra`, `docs` để tìm auth, secrets, token storage, concurrency, VNPAY và framework indicators.

Lệnh runtime/build/test:

- `dotnet --info` chạy thành công, cho thấy SDK `9.0.103`, host/runtime `9.0.2`, Windows x64.
- `dotnet build spikes/keycloak-auth/KeycloakAuthSpike.csproj -v:minimal` chạy thành công trước khi scope đổi sang review code.
- `dotnet build spikes/vnpay/VnpaySpike.csproj -v:minimal` chạy thành công trước khi scope đổi sang review code.
- `dotnet build spikes/booking-concurrency/BookingConcurrencySpike.sln -v:minimal` trả `Build FAILED` với `0 Warning(s), 0 Error(s)`.
- Bằng chứng người dùng cung cấp: `dotnet test spikes/booking-concurrency/tests/BookingConcurrencySpike.Tests/BookingConcurrencySpike.Tests.csproj` restore/build thành công, connect PostgreSQL 16.3, pass `14/14` test trong `5.2s` test duration / `11.1s` tổng thời gian build.
- Các lệnh audit/lint/benchmark khác được bỏ qua theo chỉ dẫn: "review code k can build".

## Environment

- OS: Windows 10 x64
- Shell: PowerShell
- .NET SDK: `9.0.103`
- .NET host/runtime: `9.0.2`
- Review date: 2026-08-13
- Booking test database theo output người dùng cung cấp: PostgreSQL 16.3 trên x86_64-pc-linux-musl.
- Dependency audit/lint/OpenAPI/container scan: chưa thu thập do scope đã đổi sang review code.

## Acceptance criteria matrix

| Criterion | Status | Evidence |
|---|---|---|
| Production scaffold tách khỏi demo PoC | Partial | `production/backend/README.md:1`, `production/frontend/README.md:1`, `production/tests/README.md:1` chỉ là placeholder; PoC vẫn nằm dưới `poC/MapEditor`. |
| Production không phụ thuộc Razor/global JS/JSON PoC | Unproven | Không có production code để kiểm tra ngoài placeholder. |
| PostgreSQL là source of truth, không dùng SQLite/JSON cho booking | Partial | Booking spike dùng PostgreSQL schema trong `spikes/booking-concurrency/schema/V001__create_spike_schema.sql`; production chưa có. |
| Không dùng Redis làm inventory source chính | Pass for implemented code | Redis chỉ xuất hiện trong docs như phương án rejected/exploratory; chưa có production code. |
| Chỉ dùng .NET 9 | Partial | Các spike target/build dưới `net9.0`; production project chưa có. |
| React + TypeScript | Partial | React map spike có TypeScript strict tại `spikes/react-map/tsconfig.json:16`; production frontend chưa có. |
| Keycloak Authorization Code + PKCE basics | Partial | `infra/keycloak/realm-export.json:30-33` có public client, standard flow enabled, implicit/direct grants disabled; PKCE enforcement chưa được chứng minh trong code review. |
| JWT Bearer protected API | Partial | `spikes/keycloak-auth/Program.cs:7-23` cấu hình JwtBearer; protected endpoints require role ở lines 39-46. Production API chưa có. |
| Không lưu token trong local/session storage | Unproven | Chưa có production frontend/auth handler; static review không thấy storage token trong source được review. |
| Reserved seating concurrency | Pass for spike, partial for production | Conditional update và TTL có tại `HoldService.cs:19`, `HoldService.cs:74-85`, `SpikeDb.cs:59-68`; user-supplied `dotnet test` pass 14/14. Vẫn thiếu bounded retry và committed benchmark artifacts. |
| GA không oversell | Pass for spike, partial for production | `SpikeDb.cs:151-154` có atomic capacity check và schema CHECK tại `V001__create_spike_schema.sql:53`; user-supplied `dotnet test` pass 14/14. |
| Idempotency | Pass for spike, partial for production | Record dùng unique `(scope, actor_id, key_hash)` tại `V001__create_spike_schema.sql:121`; service xử lý replay/conflict tại `HoldService.cs:45-62`; user-supplied `dotnet test` pass 14/14. Chưa có production API integration. |
| Payment race late success | Pass for booking spike, fail for VNPAY endpoint | Booking test project pass 14/14 và có late-success tests; VNPAY endpoint chỉ comment transition. |
| Konva benchmark 1k/10k/50k | Fail | React map hard-code `generateSeats(2200)` tại `spikes/react-map/src/SeatingMap.tsx:38`; không thấy benchmark report. |
| VNPAY signed fixtures và negative fixtures | Fail | Có `spikes/vnpay/fixtures/` nhưng chưa có committed evidence từ fixture execution; endpoint thiếu negative state checks. |
| Production backend scaffold | Fail | Chỉ có `production/backend/README.md:1-2`. |
| Production frontend scaffold | Fail | Chỉ có `production/frontend/README.md:1-2`. |
| Production tests | Fail | Chỉ có `production/tests/README.md:1`. |
| Docs aligned with code | Partial | Docs mô tả production decisions mạnh hơn phần code đã có, đặc biệt production scaffold và browser token handler. |

## Findings

### P0

Không xác nhận P0 qua static inspection vì repo chưa có production payment/auth/booking code. Một số P1 sẽ trở thành P0 nếu được promote nguyên trạng vào production.

### P1

**S00-REV-001 - P1 - Production scaffold chỉ là placeholder**

- File/line: `production/backend/README.md:1`, `production/frontend/README.md:1`, `production/tests/README.md:1`
- Vấn đề: Production backend, frontend và tests bắt buộc chưa được triển khai. Các thư mục chỉ chứa README placeholder.
- Tác động: Sprint 1 không có baseline production an toàn; protected API, health checks, migrations, CORS, logging, Problem Details, runtime config và E2E contracts đều chưa được chứng minh.
- Evidence: Static file listing cho thấy dưới `production/` chỉ có ba README.
- Khuyến nghị: Tạo solution .NET 9 API thật, React TypeScript SPA, test projects, config templates, migrations và CI-ready commands trước khi bắt đầu Sprint 1 foundation.
- Blocker Sprint 1/pilot: Có.

**S00-REV-002 - P1 - VNPAY IPN endpoint trả success khi chưa validate order authoritative**

- File/line: `spikes/vnpay/Program.cs:16-29`
- Vấn đề: IPN validate signature rồi trả success cho response code `00`, nhưng phần check order status/update state chỉ là comment. Chưa có order lookup, amount check, currency check, duplicate event persistence, expired-order handling hoặc reconciliation state.
- Tác động: Nếu copy vào production, hệ thống có thể sai state khi payment mismatch/replay/late success và có thể mất nghĩa vụ refund.
- Evidence: `Program.cs:26-29` comment transition paid/late-success thay vì implement; `VnpayService.cs:42-57` chỉ trả signature validity, `txnRef` và response code.
- Khuyến nghị: Implement provider event table, signed fixture suite, amount/currency/order validation, idempotent provider event handling, payment state machine, reconciliation job và refund exception workflow.
- Blocker Sprint 1/pilot: Có.

**S00-REV-003 - P1 - Browser token-handler decision chưa được implement**

- File/line: `docs/security/authentication-authorization.md:18-29`, `production/frontend/README.md:1`
- Vấn đề: Docs yêu cầu BFF hoặc SPA memory-only token handling, nhưng chưa có production auth handler. Keycloak spike chỉ demo API-side JWT validation.
- Tác động: Sprint 1 sẽ bắt đầu khi chưa chọn/chứng minh token storage, refresh, logout, revoke và CSRF model.
- Evidence: Production frontend chỉ là placeholder; không có code BFF, PKCE client, memory storage, logout, revoke hoặc CSRF behavior.
- Khuyến nghị: Chốt BFF hoặc SPA PKCE memory-only qua ADR, implement auth flow tối thiểu, test không lưu token trong `localStorage`/`sessionStorage` và chứng minh logout/revoke.
- Blocker Sprint 1/pilot: Có.

**S00-REV-004 - P1 - Booking spike chưa có bounded retry trong service**

- File/line: `spikes/booking-concurrency/src/BookingConcurrencySpike/Domain/HoldService.cs:110-114`, `spikes/booking-concurrency/src/BookingConcurrencySpike/Domain/HoldService.cs:201-204`
- Vấn đề: Deadlock/serialization exception được phân loại thành `Deadlock` và trả về caller, nhưng service/API endpoint chưa có bounded retry loop với jitter/backoff.
- Tác động: Dưới contention, caller phải tự retry nhất quán; critical booking flow có thể fail dù conflict DB là retryable.
- Evidence: Catch block trả failure trực tiếp và comment nói caller nên retry. User-supplied `dotnet test` pass 14/14, nên đây là production hardening gap chứ không phải spike invariant failure.
- Khuyến nghị: Bọc transaction create-hold bằng bounded retry policy cho SQLSTATE `40001`/`40P01`, ghi retry count, cap attempts và expose retry metrics.
- Blocker Sprint 1/pilot: Có.

### P2

**S00-REV-005 - P2 - JWT validation còn thiên về development và chưa explicit signing-key validation**

- File/line: `spikes/keycloak-auth/Program.cs:10-22`
- Vấn đề: `RequireHttpsMetadata = false` hard-code cho dev và `ValidateIssuerSigningKey` chưa explicit. Issuer/audience defaults bị lặp bằng literal thay vì hoàn toàn config-driven.
- Tác động: Dễ vô tình mang dev settings sang production; JWT acceptance rules khó audit hơn.
- Evidence: `Program.cs:12` tắt HTTPS metadata; validation parameters có issuer/audience/lifetime nhưng chưa explicit signing-key validation.
- Khuyến nghị: Dùng environment-specific config với production HTTPS metadata, explicit `ValidateIssuerSigningKey = true`, test role/audience mapper và negative `401`/`403`.
- Blocker Sprint 1/pilot: Có đối với production API; chấp nhận được nếu chỉ coi là spike limitation.

**S00-REV-006 - P2 - VNPAY spike có hard-coded demo secret fallback**

- File/line: `spikes/vnpay/VnpayService.cs:17-18`
- Vấn đề: Service fallback sang `DEMO_TMNCODE` và `DEMO_HASHSECRET_8080808080808080`.
- Tác động: Làm yếu kỳ vọng secret management; production code copy từ đây có thể chạy im lặng với default signing secret.
- Evidence: Constructor dùng literal fallback khi thiếu config key.
- Khuyến nghị: Production code phải fail fast khi thiếu provider secret và chỉ đọc secret từ environment/secret manager. Fixture secret cần nằm trong test-only config rõ ràng.
- Blocker Sprint 1/pilot: Có nếu promote code; nếu không thì là spike limitation.

**S00-REV-007 - P2 - React/Konva benchmark scope chưa đạt**

- File/line: `spikes/react-map/src/SeatingMap.tsx:38`, `spikes/react-map/src/SeatingMap.tsx:129-146`
- Vấn đề: Map hard-code 2.200 seats và render tất cả seat trong một layer. Chưa có dataset switch 1.000/10.000/50.000, FPS metric, hit-test latency, batch availability update metric, memory leak evidence, LOD hoặc culling.
- Tác động: Chưa thể accept Konva làm baseline an toàn cho reserved seating map mật độ cao.
- Evidence: `generateSeats(2200)` và render path trực tiếp `seats.map(...)`.
- Khuyến nghị: Thêm benchmark harness với selectable seat counts, đánh giá viewport culling/LOD, đo FPS/memory và lưu kết quả vào `docs/spikes` hoặc thư mục results phù hợp.
- Blocker Sprint 1/pilot: Có nếu pilot gồm reserved seating map; không blocker nếu MVP slice chỉ GA.

**S00-REV-008 - P2 - React prototype thiếu accessibility fallback và keyboard selection**

- File/line: `spikes/react-map/src/SeatingMap.tsx:19-33`, `spikes/react-map/src/SeatingMap.tsx:127-146`
- Vấn đề: Canvas seats chỉ hỗ trợ click/tap; chưa có accessible list alternative, ARIA state, keyboard navigation hoặc focus behavior.
- Tác động: Seat selection chưa accessible và sẽ fail accessibility smoke criteria.
- Evidence: Seat groups chỉ định nghĩa `onClick`/`onTap`.
- Khuyến nghị: Thêm seat list/table đồng bộ, keyboard/focus model, semantic selection state và smoke tests.
- Blocker Sprint 1/pilot: Có nếu reserved seating UI nằm trong pilot.

**S00-REV-009 - P2 - Expiry worker/reclaim path chưa được chứng minh an toàn cho production**

- File/line: `spikes/booking-concurrency/src/BookingConcurrencySpike/Data/SpikeDb.cs:36-40`, `spikes/booking-concurrency/schema/V001__create_spike_schema.sql:79`
- Vấn đề: Schema có index expiry và conditional update có thể reclaim expired held seats, nhưng chưa có production worker dùng `FOR UPDATE SKIP LOCKED`, batch size, graceful shutdown, metrics hoặc idempotent release.
- Tác động: Expired holds có thể tích tụ hoặc chỉ được reclaim khi có hold request mới.
- Evidence: Có expiry index, nhưng không thấy background worker trong production; booking code chủ yếu reclaim qua conditional update khi create hold.
- Khuyến nghị: Implement expiry worker dùng database time, `SKIP LOCKED`, bounded batch size, metrics và invariant tests.
- Blocker Sprint 1/pilot: Có.

### P3

**S00-REV-010 - P3 - Docker compose chứa development credentials**

- File/line: `infra/docker/docker-compose.keycloak.yml:9-11`, `infra/docker/docker-compose.keycloak.yml:33`, `infra/docker/docker-compose.spike.yml:14`
- Vấn đề: Compose files có literal development passwords.
- Tác động: Chấp nhận được cho local spike nếu document rõ, nhưng rủi ro nếu copy sang production hoặc secret scan không có allowlist chuẩn.
- Evidence: Keycloak và PostgreSQL passwords nằm trong compose environment variables.
- Khuyến nghị: Gắn nhãn/document local-only fixtures, cung cấp `.env.example`, và cấu hình secret scanner allowlist thật chặt.
- Blocker Sprint 1/pilot: Không, trừ khi dùng các file này làm deployment config.

**S00-REV-011 - P3 - Sprint 0 planning checkboxes stale**

- File/line: `docs/planning/sprints/sprint-00-technical-validation.md:37-119`
- Vấn đề: Task Sprint 0 vẫn để unchecked dù một số spike đã được implement.
- Tác động: Delivery status mơ hồ; reviewer khó phân biệt done, partial và blocked nếu không có report riêng.
- Evidence: Acceptance items ở DB, FE, auth và VNPAY vẫn là `[ ]`.
- Khuyến nghị: Cập nhật sprint plan với trạng thái thực tế và link tới evidence/report artifacts sau khi fix.
- Blocker Sprint 1/pilot: Không, nhưng gây nhiễu planning.

## Security review

Điểm tích cực đã xác nhận:

- Keycloak SPA client là public client, standard flow enabled, implicit/direct grants disabled tại `infra/keycloak/realm-export.json:30-33`.
- API spike dùng `JwtBearer` và role policies tại `spikes/keycloak-auth/Program.cs:7-29`.
- Static search không thấy JWT/refresh token hard-code trong production/spike source đã review.
- React map source không dùng `localStorage` hoặc `sessionStorage`.

Security gaps:

- Chưa có production API authorization, tenant/resource authorization, CSRF, CORS, rate limiting, structured redaction hoặc Problem Details implementation.
- JWT signing-key validation chưa explicit trong `spikes/keycloak-auth/Program.cs`.
- VNPAY code có demo secret fallbacks và thiếu authoritative payment validation.
- Dependency vulnerability scans, SAST, secret scan, OpenAPI lint và Docker/IaC scan chưa chạy do scope đã đổi.

## Performance/concurrency results

Bằng chứng runtime booking concurrency do người dùng cung cấp sau review static ban đầu:

- Command: `dotnet test spikes/booking-concurrency/tests/BookingConcurrencySpike.Tests/BookingConcurrencySpike.Tests.csproj`
- Result: `14` total, `0` failed, `14` succeeded, `0` skipped.
- Test duration: `5.2s`; total build/test time: `11.1s`.
- Database: PostgreSQL 16.3 on x86_64-pc-linux-musl.

Code-level evidence:

- Reserved seat TTL là 15 phút tại `HoldService.cs:19`.
- Reserved seat conditional update chỉ nhận `AVAILABLE` hoặc expired `HELD` tại `SpikeDb.cs:59-68`.
- GA capacity update atomic với `held_quantity + sold_quantity + @Quantity <= sellable_capacity` tại `SpikeDb.cs:151-154`.
- Schema enforce non-negative counters và `held_quantity + sold_quantity <= sellable_capacity` tại `V001__create_spike_schema.sql:48-53`.
- Tests có case 100/500/1000 contenders cùng seat tại `AllTests.cs:26-28` và print p50/p95/p99 tại `AllTests.cs:63-75`.

Evidence còn thiếu:

- Artifact commit chứa p50/p95/p99 measured results.
- Artifact commit chứa success/conflict/error counts từ run.
- Artifact commit chứa deadlock/retry counts từ run.
- DB locks/waits.
- Connection usage.
- Benchmark hardware/topology/dataset.
- React map load/FPS/hit-test/memory results.

## Documentation drift

- `docs/architecture/technology-stack.md:11-18` định nghĩa production stack, nhưng `production/` chưa implement.
- `docs/security/authentication-authorization.md:18-29` yêu cầu browser token-handler decision; code chưa có implementation.
- `docs/api/api-contract.md:13-25` yêu cầu JWT bearer, CSRF cho BFF và idempotency headers; production API chưa có.
- `docs/planning/sprints/sprint-00-technical-validation.md:166-168` kỳ vọng demo Konva map, Keycloak/JWT/logout/revoke và VNPAY signed fixtures; code chỉ hỗ trợ một phần.
- `docs/architecture/specs.md` vẫn có phần Redis/SQLite exploratory, nhưng tài liệu đã ghi rõ exploratory và defer sang booking consistency docs mới hơn, nên đây chưa phải production drift.

## ADR status changes

Khuyến nghị cập nhật ADR trước Sprint 1:

- Chuyển ADR-002 BFF/token-handler từ pending sang implementation đã chọn rõ ràng, hoặc giữ Sprint 1 blocked.
- Giữ ADR-003 relational source of truth ở trạng thái accepted; spike hiện align ở mức schema.
- Giữ ADR-004 inventory locking accepted với điều kiện implement bounded retry và expiry worker.
- Giữ ADR-007 Konva baseline ở trạng thái provisional cho tới khi có benchmark evidence 1k/10k/50k.
- Thêm/hoàn thiện ADR hoặc integration contract cho VNPAY, bao gồm IPN authority, reconciliation, refund policy và fixture suite.

## Sprint 1 blockers

- Implement production backend/frontend/tests scaffold thật.
- Chọn và implement browser token-handler model.
- Harden JWT validation và chứng minh `401`/`403`/logout/revoke behavior.
- Implement production-safe booking retry và expiry worker patterns.
- Hoàn thiện VNPAY authoritative IPN contract và negative fixture tests.
- Commit benchmark evidence cho database concurrency và Konva map performance.
- Thêm baseline CI commands cho build, test, lint, dependency scan, secret scan và OpenAPI validation.

## Recommended actions

1. Chỉ coi spike code là reference; không promote trực tiếp vào production.
2. Xây Sprint 1 foundation quanh .NET 9 API solution thật, React TypeScript app, PostgreSQL migrations và test projects.
3. Thêm executable review script hoặc CI pipeline chạy build/test/audit/lint và ghi benchmark artifacts.
4. Chuyển acceptance criteria Sprint 0 thành evidence links: logs, result CSV/JSON, screenshots và fixture outputs.
5. Ưu tiên payment/auth/concurrency blockers trước UI polish.

## Final verdict

- FAIL
