# Architecture Decision Records

ADR ghi lại quyết định có ảnh hưởng dài hạn. Trạng thái: `Proposed`, `Accepted`, `Superseded`, `Deprecated`.

| ADR | Quyết định | Trạng thái |
|---|---|---|
| [001](001-spa-first.md) | SPA-first, SSR giới hạn cho auth | Accepted |
| [002](002-bff-authentication.md) | Keycloak + JWT; token handler cần spike | Partially Accepted |
| [003](003-relational-source-of-truth.md) | PostgreSQL là nguồn booking chính thức | Accepted |
| [004](004-inventory-locking.md) | Conditional update/row lock chống overbooking | Proposed |
| [005](005-realtime-protocol.md) | SSE trước, WebSocket khi cần hai chiều | Proposed |
| [006](006-outbox-messaging.md) | Transactional outbox/inbox | Proposed |
| [007](007-map-rendering.md) | Canvas/Konva cho editor và seat viewer | Proposed |
| [008](008-frontend-framework.md) | React + TypeScript cho SPA | Accepted |
| [009](009-backend-stack.md) | ASP.NET Core/.NET 10 LTS + PostgreSQL (amended 2026-10-21) | Accepted |
| [010](010-backend-modular-monolith.md) | Backend modular monolith trước, microservice sau | Accepted |
| [011](011-aspnet-identity-openiddict-auth-contract.md) | ASP.NET Identity + OpenIddict authentication contract | Accepted |
| [012](012-booking-ticketing-admission-database-separation.md) | Điều kiện tách database Booking, Ticketing và Admission | Proposed |

Mỗi thay đổi quyết định phải tạo ADR mới và đánh dấu ADR cũ `Superseded`; không sửa lịch sử để che mất lý do ban đầu.
