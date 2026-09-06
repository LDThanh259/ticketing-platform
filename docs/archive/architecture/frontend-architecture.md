# Frontend architecture cho SPA

**Trạng thái:** Draft baseline  
**Tham chiếu:** [`rendering-strategy.md`](rendering-strategy.md)  
**Cập nhật:** 2026-08-13

## 1. Mục tiêu

- Một SPA production không phụ thuộc cấu trúc Razor/JavaScript của PoC.
- Tách domain customer, organizer và admin nhưng dùng chung platform/design system.
- Tương tác map/realtime mượt, tải ban đầu có kiểm soát.
- Auth, authorization, errors và telemetry nhất quán.
- Có thể kiểm thử và triển khai độc lập backend.

## 2. Framework đã chọn

Frontend production dùng **React + TypeScript** theo ADR-008. Sprint 0 chỉ còn chốt các thư viện phụ trợ dựa trên:

- Router, forms, server-state/query, accessibility và testing ecosystem.
- Data fetching/cache và realtime integration.
- Bundle/runtime cost trên thiết bị mục tiêu.
- Khả năng tích hợp Konva/canvas và PWA scanner.
- Chính sách hỗ trợ dài hạn.

Code demo JavaScript/Razor không được dùng làm cấu trúc production.

## 3. Application topology

Khuyến nghị một monorepo và nhiều deployable SPA nếu security/scale tổ chức yêu cầu:

```text
apps/
  customer-web/
  organizer-portal/
  admin-portal/
  scanner-pwa/
packages/
  design-system/
  api-client/
  auth-client/
  telemetry/
  map-engine/
  domain-types/
```

MVP có thể deploy customer + organizer trong một SPA, nhưng admin nên có entry/deployment riêng để giảm exposure và bundle. Shared package không được chứa business state toàn cục.

## 4. Module boundaries

- `app`: bootstrap, router, providers, error boundary.
- `auth`: session bootstrap, login redirect, permission helpers.
- `catalog`: discovery, event detail, SEO metadata input.
- `seat-map`: map loader, renderer, availability overlay, selection.
- `booking`: hold, countdown, order, payment handoff/status.
- `tickets`: wallet, QR presentation.
- `organizer`: event wizard, map editor, inventory/pricing, operations.
- `admin`: review, support, refund, audit.
- `shared`: pure UI/utilities; không import ngược feature.

Dependency rule: feature có thể import shared/platform; feature không deep-import implementation của feature khác. Giao tiếp qua public API/domain events/router state.

## 5. State strategy

Phân biệt rõ:

### Server state

Event, map snapshot, availability, hold, order, payment và tickets. Dùng query cache có:

- Stable query keys gồm tenant/event/show/user scope.
- Stale time theo loại dữ liệu.
- Cancellation khi đổi route/show.
- Invalidation từ mutation/realtime event.
- Không persist dữ liệu nhạy cảm tùy tiện vào local storage.

### Client state

Viewport, modal, selected tab, polygon draft, form draft. Giữ gần component/feature; chỉ global khi nhiều route thật sự dùng chung.

### Transaction state

Hold/order/payment không được suy diễn chỉ từ cache. Sau reconnect/reload luôn refetch authoritative resource.

## 6. Routing

- Stable, bookmarkable routes: `/events/:slug`, `/shows/:id/seats`, `/checkout/:orderId`, `/tickets/:id`.
- Organizer routes có organization context: `/org/:orgId/events/:eventId/...`.
- Route loader kiểm tra session và fetch bootstrap cần thiết.
- Route guard chỉ hướng dẫn UI; API vẫn authorize.
- Unknown/expired resource có error page và recovery CTA.
- Payment return route chỉ nhận opaque reference rồi poll/refetch server status.

## 7. Authentication integration

- SPA gọi `/api/v1/session` khi bootstrap.
- Login là full navigation đến `/auth/login?returnUrl=...`.
- BFF session cookie HttpOnly; SPA giữ user/session projection trong memory.
- State-changing request gửi CSRF token.
- `401` trigger session refresh/re-login có kiểm soát; tránh retry loop.
- `403` hiển thị access denied phù hợp; không tự chuyển tenant để né lỗi.

## 8. Map engine

`map-engine` là package độc lập với UI framework ở mức có thể:

- Adapter Konva/canvas quản lý stage/layers/nodes.
- Map schema parser + version migration.
- Coordinate transform, zoom/pan, hit testing.
- Editor commands: add/move/delete polygon/seat, undo/redo.
- Viewer overlay: availability, selection, LOD.
- Không chứa booking API hoặc auth logic.

Editor giữ command history để undo/redo; autosave draft dùng debounce + version/ETag. Published map immutable.

## 9. Realtime

- Một connection manager theo authenticated session/origin.
- Subscribe theo show/event scope đã authorize.
- Event có ID/version; drop duplicate, phát hiện gap và refetch snapshot.
- Exponential backoff + jitter, visibility-aware reconnect.
- UI thể hiện disconnected/stale state; không giả định seat vẫn available.
- Mutation response cập nhật cache ngay, realtime event xác nhận/correct.

## 10. Checkout resilience

- Hold countdown dựa trên `expiresAt` server và estimated clock offset; không quyết định expiry ở client.
- Draft buyer form có thể giữ trong memory/session storage nếu không chứa dữ liệu quá nhạy cảm.
- Nút submit chống double-click nhưng server idempotency là lớp quyết định.
- Reload checkout khôi phục từ order/hold API.
- Payment pending có polling với backoff; dừng ở terminal state.
- Không hiển thị success chỉ dựa vào payment provider redirect query.

## 11. Error handling

- Parse `application/problem+json` thành typed error.
- Validation error gắn đúng field; conflict inventory đưa user trở lại selection.
- Global error boundary cho render failure; feature boundary cho map/chart.
- Retry tự động chỉ cho idempotent GET và lỗi transient được allowlist.
- Mutation retry chỉ khi có idempotency key và policy rõ.
- Mọi error UI có correlation ID khi cần support.

## 12. Performance budget

Baseline cần xác nhận bằng NFR:

- Initial customer route JS gzip ≤ 200 KB; lazy-load map/checkout/admin.
- LCP p75 ≤ 2.5 s trên profile mobile mục tiêu.
- INP p75 ≤ 200 ms; CLS p75 ≤ 0.1.
- Seat map interaction mục tiêu 60 FPS, không block main thread > 50 ms thường xuyên.
- Map lớn dùng LOD/culling/batching và worker cho computation nặng nếu benchmark yêu cầu.

## 13. SEO cho SPA public routes

- Canonical URLs, sitemap và server/edge-generated social metadata.
- Prerender/static generation cho landing/event detail nếu crawl measurement yêu cầu.
- Structured data validation trong CI/E2E.
- Không prerender personalized/inventory/order content.
- SEO fallback là capability riêng, không biến transaction app thành SSR mặc định.

## 14. Accessibility

- WCAG 2.2 AA là baseline cho UI thông thường.
- Keyboard navigation, focus management, live region cho availability/error.
- Seat map canvas phải có accessible alternative/list selection cho tác vụ cốt lõi.
- Không chỉ dùng màu để biểu thị seat state.
- Modal có focus trap, restore focus và escape behavior.

## 15. Testing frontend

- Unit: pure domain/UI utilities.
- Component: forms, permission views, map controls với accessibility assertions.
- Contract: generated API types và mock server từ OpenAPI.
- Integration: hold/checkout cache/realtime behavior.
- E2E: critical journeys trên browser thật.
- Visual regression: design system, event detail, seat state legend, receipt.
- Performance: bundle check, Lighthouse/Web Vitals và map benchmark dataset.

## 16. Build, release và observability

- Lockfile, reproducible build, dependency/SBOM scan.
- Source maps upload riêng và hạn chế public access khi cần.
- Runtime config không bake secret vào bundle.
- Release version gắn vào logs/traces/error reporting.
- Feature flags có owner, expiry và safe default.
- Canary và rollback static assets + API compatibility.

## 17. Definition of Done cho feature SPA

- Loading/empty/error/success/reconnect states.
- Responsive + keyboard + screen reader path cơ bản.
- Authorization UX và server contract.
- Analytics/telemetry không chứa PII ngoài policy.
- Unit/component/E2E phù hợp rủi ro.
- Bundle impact và performance budget được kiểm tra.
- API backward compatibility và rollback được xác nhận.
> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
