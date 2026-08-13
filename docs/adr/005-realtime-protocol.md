# ADR-005: SSE là realtime transport mặc định cho customer availability

**Trạng thái:** Proposed

## Context

Seat availability chủ yếu là server-to-client; commands vẫn qua HTTP. Client cần reconnect và snapshot recovery.

## Decision

Dùng SSE cho customer/organizer live updates ở MVP. Event có ID/resource version; reconnect refetch snapshot khi gap. Scanner hoặc collaboration hai chiều có thể dùng WebSocket qua ADR riêng.

## Consequences

- Browser API/reconnect đơn giản, phù hợp one-way updates.
- Cần heartbeat, connection limits, proxy buffering config và authorization.
- Không dựa vào Redis Pub/Sub đơn thuần để replay; snapshot là recovery baseline.

## Alternatives

- WebSocket toàn hệ thống: linh hoạt nhưng phức tạp hơn nhu cầu MVP.
- Polling: fallback khi SSE lỗi, không phải primary ở hot event.

## Validation

20.000 concurrent viewers/hot show, reconnect storm, proxy/CDN behavior, mobile network và auth expiry.

