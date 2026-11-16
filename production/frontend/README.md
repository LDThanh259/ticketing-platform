# Ticketing Platform Frontend

Cập nhật 2026-10-21 theo source baseline `382ea5c43c7d0bf0aa4a9964627d2cc8810b7552`. Mô tả implementation, chưa phải kết quả build/test hay nghiệm thu staging.

## Stack và điểm vào

React 18 + TypeScript + Vite 5 + Router 6 + Tailwind 3; Konva/react-konva, SignalR và Vitest/Testing Library. Version khai báo tại [package.json](package.json), resolve tại [lockfile](package-lock.json).

[main.tsx](src/main.tsx) gắn router, ErrorBoundary, AuthProvider/ToastProvider và service worker. [App.tsx](src/App.tsx) sở hữu routes: public catalog/event, account/ticket wallet, checkout/payment, organizer/admin, scanner. Template không chứng minh route active; TypeScript chỉ include src: [tsconfig](tsconfig.json).

## Chạy local

CI/Docker dùng Node 24: [Dockerfile](Dockerfile), [CI](../../.github/workflows/ci.yml). Từ repository root:

```powershell
cd production/frontend
npm ci
$env:VITE_API_BASE_URL = 'http://localhost:5000'
npm run dev
```

Có thể đặt VITE_API_BASE_URL trong .env.local thay environment shell. Vite dùng port 5173/strictPort và không có dev API proxy: [config](vite.config.ts). Backend cần chạy, CORS cho đúng origin và cookie hostname phù hợp; tránh trộn localhost/127.0.0.1.

Stack Docker tích hợp: [local guide](../../docs/docker-local-development.md). Image frontend dùng base URL rỗng, [Nginx](nginx.conf) proxy same-origin; frontend port mặc định 3000: [Compose](../docker-compose.yml). Lệnh đã đối chiếu config/scripts, chưa chạy lại trong đợt sửa prose.

## Authentication hiện tại

1. [AuthProvider.login](src/shared/auth.tsx) vào trang SPA /auth?redirect=..., không trực tiếp mặc định chuyển tới Keycloak.
2. Account UI gọi register/login/MFA API; backend đặt auth-server cookie sau xác minh: [AccountController](../backend/src/Modules/Ticketing.Identity/Api/AccountController.cs).
3. BFF /auth/login tạo state/PKCE, redirect tới AuthServer:Issuer/connect/authorize; callback đổi code phía server rồi đặt HttpOnly ticketing_session: [AuthController](../backend/src/Modules/Ticketing.Identity/Api/AuthController.cs).
4. Frontend đọc /api/v1/session, refresh qua BFF; permission/role là gợi ý render, backend kiểm quyền/scope từng request. [auth](src/shared/auth.tsx), [ProtectedRoute](src/shared/ProtectedRoute.tsx).
5. [apiFetch](src/shared/apiClient.v2.ts) gửi credentials, correlation ID và CSRF cookie/header. Access/refresh token không được giao browser storage.
6. Auth server hiện là OpenIddict nhúng; Keycloak bearer schemes/modes còn cho tương thích/migration, không bắt buộc cho login local. [Identity wiring](../backend/src/Modules/Ticketing.Identity/IdentityModuleExtensions.cs), [ADR-011](../../docs/adr/011-aspnet-identity-openiddict-auth-contract.md).

## Chức năng và ranh giới

- Catalog/event, GA/seat selection, hold/checkout, payment return đọc server status: [catalog](src/catalog), [checkout](src/checkout), [payment](src/payment).
- Account/profile/security/devices/MFA và ticket wallet: [auth](src/auth), [tickets](src/tickets).
- Organizer event workspace/map editor và admin theo quyền: [organizer](src/organizer), [map](src/map), [admin](src/admin).
- Scanner camera/manual QR, online check-in, offline bundle/queue/sync; Android là WebView shell: [scanner](src/scanner), [Android README](../android-scanner/README.md).
- Service worker cache shell/assets, loại API/auth/hubs/health; IndexedDB mã hóa dữ liệu offline riêng. Offline có giới hạn revoke/conflict, không đồng nghĩa online exactly-once: [worker](public/service-worker.js), [offline](src/scanner/offlineScanner.ts), [policy](../../docs/product/decision-backlog.md).

Không cam kết render 50.000 ghế/capacity/SLA từ demo. Benchmark thiết bị và staging evidence là gate riêng.

## Test và build

Trong production/frontend:

```powershell
npm run typecheck
npm run lint
npm test
npm run build
npm run check-format
npm run check:api
```

[Vitest config](vitest.config.ts) dùng jsdom và src/**/*.test.{ts,tsx}. Build chạy TypeScript + Vite và tạo dist, không tự chứng minh journey pass.

check:api sinh lại [api.generated.ts](src/shared/api.generated.ts) từ [OpenAPI](../../docs/api/openapi.yaml) rồi kiểm diff, có ghi generated file. Gate này không tự chứng minh spec khớp backend runtime. format ghi file; check-format chỉ kiểm: [scripts](package.json).

CI baseline chưa chạy npm test; FIX-004 trong [kế hoạch](../../docs/reviews/2026-10-21-remediation-plan.md) sẽ thêm gate. Không dùng README làm bằng chứng CI đã pass.

## Design tokens và bàn giao

Token UI mới là --tbx-* trong [tokens.css](src/shared/tokens.css), expose qua [Tailwind](tailwind.config.ts). Style cũ còn trong [ticketbox.css](src/components/ticketbox/ticketbox.css); kiểm usage trước khi dọn.

Xem [kiến trúc](../../docs/00-tong-quan/kien-truc-tong-the.md), [kế hoạch](../../docs/reviews/2026-10-21-remediation-plan.md), [vòng xác minh](../../docs/reviews/2026-10-21-verification-prompts.md). Đợt cập nhật này chưa chạy build/test/preview, chưa xác minh accessibility/performance/readiness toàn ứng dụng.
