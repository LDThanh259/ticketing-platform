# Sprint 01 — Production foundation

**Thời lượng:** 1 tuần  
**Trạng thái:** In Progress — S01-BE-02/BE-03/BE-04/AUTH/FE-02/CI-02/CI-03/CI-04 done; S01-CI hoàn tất
**Outcome:** SPA gọi được BFF/API qua authenticated session trên integrated environment, database migrations chạy tự động và CI/CD có quality gates cơ bản.

## 1. Điều kiện đầu vào

- React + TypeScript ADR Accepted và thư viện phụ trợ đã chốt.
- Database/locking ADR Accepted.
- Keycloak test realm và token-handler/BFF topology Accepted.
- Repo/module layout và deployment target ban đầu được quyết định.
- Sprint 00 benchmark không có blocker critical chưa xử lý.

## 2. Ngoài phạm vi

- Chưa xây event/catalog đầy đủ.
- Chưa tích hợp VNPAY production.
- Chưa xây booking UI hoặc Map Editor production.
- Chưa tách microservices.
- Chưa tối ưu capacity ngoài foundation smoke baseline.

## 3. Tasks chi tiết

### Repository và build

- [ ] `S01-REP-01` — Tạo production solution/workspace tách PoC.
  - `src/frontend`, `src/backend`, `tests`, `infra` theo decision.
  - Acceptance: backend production target `net9.0`; PoC vẫn chạy/được đánh dấu reference; production không import PoC persistence/global JS.

- [ ] `S01-REP-02` — Thiết lập formatting/lint/type/build.
  - Backend warnings policy phù hợp; frontend TypeScript strict.
  - Acceptance: một command local và CI cho verify.

- [ ] `S01-REP-03` — Dependency/SBOM/secret scan baseline.
  - Acceptance: secret fixture không bị commit; critical dependency failure chặn build.

### Backend modular foundation

- [ ] `S01-BE-01` — Scaffold API/BFF và module boundaries.
  - Identity, Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission placeholders.
  - Acceptance: dependency rules/documentation; health endpoint không chứa secret.

- [x] `S01-BE-02` — Problem error/correlation/structured logging middleware.
  - Acceptance: validation/401/403/404/409/500 theo contract; correlation ID xuyên response/log.

- [x] `S01-BE-03` — Database connection và migration pipeline.
  - Initial identity/session/audit/outbox foundation tables theo scope.
  - Acceptance: clean DB migrate; repeated deploy idempotent; migration test trong CI.

- [x] `S01-BE-04` — Outbox/inbox skeleton và background worker health.
  - Acceptance: write + publish fake event, retry idempotent, backlog metric.

### Authentication/BFF

- [x] `S01-AUTH-01` — Implement login/callback/logout/session endpoints.
  - Keycloak OIDC/PKCE, JWT access token và secure cookie nếu BFF được chọn; return URL allowlist.
  - Acceptance: login → SPA → session; logout/revoke invalidates session.

- [x] `S01-AUTH-02` — Implement CSRF protection.
  - Acceptance: state-changing endpoint pass với token và fail không token/cross-origin.

- [x] `S01-AUTH-03` — Implement authorization policy skeleton.
  - Organization membership/resource scope test endpoint hoặc foundation handler.
  - Acceptance: 401/403/tenant-hidden behavior có integration tests.

- [x] `S01-AUTH-04` — Guest session foundation.
  - Chỉ tạo identity/session primitive; chưa checkout.
  - Acceptance: guest session isolated, expiry/rotation rõ và không có organizer permission.

### SPA foundation

- [ ] `S01-FE-01` — Scaffold SPA app/router/module layout.
  - React + TypeScript, public/protected/unauthorized routes.
  - Acceptance: lazy route build, 404/error boundary, runtime config không có secret.

- [x] `S01-FE-02` — Generated/typed API client baseline từ OpenAPI.
  - Problem error parser, correlation ID và request cancellation.
  - Acceptance: CI phát hiện contract/client drift.

- [ ] `S01-FE-03` — Session provider và auth navigation.
  - `/api/v1/session`, login full navigation, logout, 401/403 behavior.
  - Acceptance: refresh giữ session; revoked session quay về login không loop.

- [ ] `S01-FE-04` — Design system/accessibility foundation.
  - Tokens, button/input/modal/loading/error primitives.
  - Acceptance: keyboard/focus smoke và component tests.

- [ ] `S01-FE-05` — Telemetry foundation.
  - Release ID, client error/correlation, privacy redaction.
  - Acceptance: synthetic client error traceable, không gửi PII/token.

### CI/CD và môi trường

- [ ] `S01-CI-01` — PR pipeline.
  - Lint/type/unit/integration/OpenAPI diff/migration/security/bundle checks.

- [x] `S01-CI-02` — Integrated test environment deployment.
  - Immutable SPA/API artifacts, environment config, DB migration.
  - Acceptance: deploy lặp lại; release IDs hiển thị trong telemetry.

- [x] `S01-CI-03` — Smoke/synthetic checks.
  - SPA load, health, login/session, protected API, logout.

- [x] `S01-CI-04` — Rollback/roll-forward rehearsal.
  - Acceptance: rollback code với backward-compatible migration; ghi giới hạn.

### Documentation/operations

- [ ] `S01-DOC-01` — Local development và environment setup guide.
- [ ] `S01-OPS-01` — Dashboard cơ bản API errors/latency, DB connections, outbox backlog.
- [ ] `S01-OPS-02` — Runbook bad deployment/session outage.
- [ ] `S01-PLAN-01` — Refinement Sprint 02 theo foundation thực tế.

## 4. Test bắt buộc

- Clean migration và migration compatibility.
- Login/logout/revoke/session rotation.
- CSRF và tenant/resource authorization negative paths.
- API problem/correlation contract.
- SPA protected route/401/403/error boundary.
- Outbox retry/idempotency smoke.
- Deploy + rollback rehearsal.

## 5. Deliverables

- Production repository/workspace scaffold.
- Integrated SPA + BFF/API + database environment.
- CI quality gates và immutable artifacts.
- Initial migrations, typed API client và session flow.
- Basic dashboards/runbooks/setup docs.
- Sprint 02 ready backlog.

## 6. Rủi ro

| Rủi ro | Mitigation |
|---|---|
| Foundation scope phình | Chỉ vertical technical skeleton; không build business feature |
| IdP/environment unavailable | Adapter/fake local, nhưng integrated test phải có plan/date |
| CI/CD platform chưa chọn | Chốt trong Sprint 00 hoặc timebox platform-neutral scripts |
| OpenAPI còn draft | Chỉ generate foundation operations; compatibility gate từ đầu |
| Migration rollback không khả thi | Expand-contract và roll-forward runbook |

## 7. Demo cuối sprint

1. Deploy integrated environment từ pipeline.
2. Mở SPA, login, gọi `/api/v1/session` và protected API.
3. Chứng minh CSRF/tenant-invalid request bị chặn.
4. Ghi fake domain event vào outbox và worker xử lý idempotent.
5. Hiển thị correlation ID trên client error và dashboard/log.
6. Rollback release demo trong phạm vi an toàn.

## 8. Exit criteria

- Integrated foundation deploy tự động và smoke pass.
- Auth/session/CSRF/authorization skeleton đạt acceptance.
- Database migration và outbox foundation được test.
- SPA/API contract và telemetry hoạt động.
- Sprint 02 đạt Definition of Ready.

## 9. Sprint review

Điền cuối sprint: outcome, environment/release evidence, carried-over, defects, architecture changes và forecast.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
