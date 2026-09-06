# Sprint 00 — Technical validation

**Thời lượng:** 1 tuần  
**Trạng thái:** Ready after owners/credentials are assigned  
**Outcome:** Kiểm chứng stack đã chọn—PostgreSQL, ASP.NET Core/.NET 9, React/TypeScript, Keycloak/JWT—đồng thời chốt locking, browser token handling và VNPAY contract trước khi scaffold production.

## 1. Điều kiện đầu vào

- Product decisions PD-001–PD-007 đã ghi trong `product/decision-backlog.md`.
- Người phụ trách backend, frontend, security và payment được chỉ định.
- Có quyền tạo local/test database.
- Đã bắt đầu yêu cầu VNPAY sandbox; nếu chưa có credential, dùng signed fixture theo contract công khai/được cung cấp và ghi blocker.
- Có thể chạy Keycloak local/test realm.

## 2. Ngoài phạm vi

- Không xây production UI hoàn chỉnh.
- Không migrate code PoC sang SPA.
- Không triển khai payment production.
- Không cam kết capacity/SLA từ benchmark một máy.
- Không chọn broker/microservices nếu spike chưa cần.

## 3. Capacity allocation gợi ý

- 35% booking/database.
- 25% frontend framework/Map Engine.
- 20% BFF/auth.
- 15% VNPAY contract.
- 5% review/documentation/integration.

Điều chỉnh theo team, nhưng giữ 20% tổng capacity cho integration/review/unknowns.

## 4. Tasks chi tiết

### Database và booking

- [ ] `S00-DB-01` — Chọn PostgreSQL làm ứng viên benchmark và tạo schema spike.
  - Bao gồm `inventory_units`, `inventory_buckets`, `holds`, `hold_items`, `idempotency_records`.
  - Acceptance: migrations chạy mới/rollback hoặc reset được; constraints cơ bản được test.
  - Deliverable: schema spike + README assumptions.

- [ ] `S00-DB-02` — Implement reserved-seat hold atomic.
  - Conditional update/transaction all-or-nothing.
  - Database time quyết định expiry; lock rows theo thứ tự ổn định.
  - Acceptance: nếu một seat không available, không seat nào trong selection bị hold.
  - Tests: single, multi-seat, expired reclaim, stale hold owner.

- [ ] `S00-DB-03` — Implement GA capacity hold atomic.
  - Acceptance: `held + sold <= sellableCapacity` luôn đúng.
  - Tests: quantities, boundary capacity, oversubscription.

- [ ] `S00-DB-04` — Implement idempotency spike.
  - Same key + same fingerprint trả cùng resource.
  - Same key + different fingerprint trả conflict.
  - Acceptance: retry sau simulated timeout không tạo hold mới.

- [ ] `S00-DB-05` — Chạy concurrency/failure benchmark.
  - Reserved: 100, 500 và 1.000 contenders trên cùng seat.
  - GA: tổng demand lớn hơn capacity.
  - Thu thập p50/p95/p99, success/conflict, DB locks/deadlocks, CPU/connections.
  - Acceptance: không vi phạm invariant; báo cáo nêu rõ phần cứng/topology, không suy diễn SLA.

- [ ] `S00-DB-06` — Kiểm thử expiry/payment race bằng state prototype.
  - Acceptance: late success tạo `LateSuccessRefundPending`; không phát vé/chiếm lại inventory.
  - Deliverable: test evidence và sequence diagram cập nhật nếu cần.

### React/TypeScript và map

- [ ] `S00-FE-01` — Scaffold React + TypeScript spike với production build.
  - TypeScript strict, route-level lazy loading và package/module boundaries.
  - Acceptance: không import/reuse kiến trúc Razor/global JavaScript của PoC.

- [ ] `S00-FE-02` — Implement React prototype tối thiểu.
  - Protected route/session mock.
  - Event detail route.
  - Lazy-loaded Konva map 10.000 seats.
  - Create-hold mock mutation + problem error.
  - SSE mock reconnect/cache invalidation.
  - Accessible modal/form.

- [ ] `S00-FE-03` — Chọn thư viện phụ trợ React.
  - So sánh router, server-state/query, forms và test runner theo spike thực tế.
  - Acceptance: ghi decision về package, bundle/runtime impact và maintenance risk; không mở lại React/Vue/Angular.

- [ ] `S00-FE-04` — Benchmark Map Engine.
  - Dataset 1k/10k/50k seats trên thiết bị/profile chuẩn.
  - LOD/culling, zoom/pan, hit test, realtime batch update, cleanup.
  - Acceptance: có kết luận Konva baseline hoặc trigger đánh giá SVG/WebGL.

### Keycloak, JWT và browser token handling

- [ ] `S00-AUTH-01` — Thiết lập Keycloak test realm/client.
  - Authorization Code + PKCE, local account, roles/groups/claims, issuer/audience và signing-key rotation.
  - Acceptance: React nhận login result theo flow chuẩn; ASP.NET Core validate JWT access token đầy đủ.

- [ ] `S00-AUTH-02` — Spike browser token handler.
  - Ưu tiên BFF giữ refresh token server-side và secure HttpOnly cookie; so sánh với PKCE SPA memory-only access token.
  - Acceptance: không token trong local/session storage; logout/revoke có hiệu lực; chọn một mô hình cho Sprint 01.

- [ ] `S00-AUTH-03` — Prototype CSRF và tenant authorization.
  - Acceptance: cross-site state change bị chặn; Organizer A không đọc resource Organizer B.
  - Tests: missing/invalid CSRF, 401/403/hidden 404.

- [ ] `S00-AUTH-04` — Thiết kế guest checkout session.
  - Xác định anonymous/guest session ID, verification option, merge/link order khi tạo account.
  - Acceptance: có recommendation và câu hỏi Product còn lại; không tạo anonymous privilege escalation.

- [ ] `S00-AUTH-05` — Tích hợp Google login tùy chọn qua Keycloak.
  - Acceptance: Google account liên kết/đăng nhập được khi feature/config bật; tắt Google không ảnh hưởng local login/JWT API.

### VNPAY

- [ ] `S00-PAY-01` — Soạn integration contract VNPAY.
  - Payment URL/signing, return URL, IPN, amount units, timeouts, status mapping, refund/reconciliation.
  - Acceptance: phân biệt rõ return UX và IPN authoritative.

- [ ] `S00-PAY-02` — Xây signature/IPN fixture tests.
  - Valid, invalid signature, duplicate event, amount mismatch, unknown order, expired order.
  - Acceptance: expired order success → `LateSuccessRefundPending`.

- [ ] `S00-PAY-03` — Lập external dependency checklist.
  - Merchant/sandbox credential, callback URLs, firewall/IP allowlist nếu có, clock, contact/escalation.
  - Ghi owner và lead time vào tracker.

### Decision và documentation

- [ ] `S00-ADR-01` — Xác nhận ADR-002 token handler, ADR-004 locking và ADR-007 map benchmark; ADR-003/008 đã Accepted.
- [ ] `S00-DOC-01` — Cập nhật OpenAPI, data model, NFR assumptions từ spike.
- [ ] `S00-DOC-02` — Tạo runtime-upgrade backlog trước EOL .NET 9.
  - Xác định owner, target decision date, compatibility matrix, test scope và production deadline trước 10/11/2026.
  - Acceptance: upgrade work có milestone rõ, không bị để thành technical debt không thời hạn.
- [ ] `S00-PLAN-01` — Refinement Sprint 01 theo quyết định thực tế; estimate/capacity theo team.

## 5. Test bắt buộc

- Database integration và concurrency chạy tự động/repeatable.
- Idempotency retry sau timeout.
- Auth session/CSRF/tenant isolation.
- Framework production build, accessibility smoke và map performance profile.
- VNPAY signed fixture/dedup/late success.

## 6. Deliverables

- Benchmark report có môi trường và raw summary.
- React auxiliary-library decision và benchmark report.
- Keycloak realm/client config mẫu, JWT validation và token-handler decision.
- `docs/integrations/vnpay.md` draft.
- ADR được Accepted hoặc blocker rõ.
- Sprint 01 refined backlog.
- Prototype code nằm trong `spikes/` hoặc branch rõ ràng, không bị nhầm production.

## 7. Rủi ro

| Rủi ro | Mitigation |
|---|---|
| VNPAY credential chậm | Fixture contract; tách external onboarding task, không giả định sandbox result |
| Spike quá rộng | Timebox; ưu tiên câu hỏi quyết định, bỏ polish |
| Benchmark không đại diện | Ghi topology, không cam kết SLA; lập plan performance environment |
| React library scope phình | Chỉ chọn router/query/forms/test runner theo use case spike |
| Keycloak config/operations phức tạp | IaC/export config, realm backup, upgrade/HA runbook backlog |

## 8. Demo cuối sprint

1. Chạy 100+ requests tranh một seat và chứng minh một hold thành công.
2. Chạy GA oversubscription và chứng minh capacity invariant.
3. Demo React SPA tải lazy Konva map và nhận SSE mock update.
4. Demo Keycloak login, JWT-protected ASP.NET Core API, logout/revoke, CSRF/tenant denial theo token-handler đã chọn.
5. Demo VNPAY signed fixture, duplicate IPN và late-success outcome.
6. Trình bày scorecard/ADR decisions.

## 9. Exit criteria

- Database và locking strategy có evidence, không vi phạm invariant.
- React stack/phụ trợ và map performance được kiểm chứng.
- Keycloak/JWT hoạt động; BFF hoặc token-handler được chọn và security controls khả thi.
- VNPAY contract/unknowns/external lead time được ghi.
- Sprint 01 đạt Definition of Ready.

## 10. Sprint review

Điền cuối sprint: outcome, evidence links, ADR status, carried-over, blockers và forecast.
> **Archived 2026-09-06 — superseded.** Kế hoạch/sprint hoặc PoC cũ đã được thay thế bằng 184 work package và runbook production; nội dung không còn là kế hoạch thực thi chính. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
