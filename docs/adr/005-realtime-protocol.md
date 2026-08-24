# ADR-005: SSE là realtime transport mặc định cho customer availability

**Trạng thái:** Superseded (availability) — xem ghi chú migration bên dưới

> **Ghi chú migration (2026-08):** Realtime availability đã chuyển từ SSE sang
> **SignalR** (`AvailabilityHub` tại `/hubs/availability`, group
> `availability:show:{showId}`) theo đề án `files/refactor-sse-to-signalr-availability.md`.
> PostgreSQL NOTIFY vẫn là transport nội bộ giữa các API instance; snapshot REST
> vẫn là baseline cho initial load/reconnect/gap recovery. SSE endpoint được giữ
> song song trong cửa sổ migration (header `Deprecation: true`) và sẽ bị xóa ở
> release cleanup. Notification vẫn dùng SignalR hub riêng `/hubs/notifications`.
> Các phần còn lại của ADR này (one-way updates, snapshot recovery, heartbeat)
> vẫn đúng về nguyên tắc.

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

