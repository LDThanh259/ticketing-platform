# ADR-005: SSE là realtime transport mặc định cho customer availability

**Trạng thái:** Superseded (availability)  
**Superseded by:** SignalR `AvailabilityHub` — migration 2026-08  
**Implementation guide:** [`files/refactor-sse-to-signalr-availability.md`](../../files/refactor-sse-to-signalr-availability.md)

> **Ghi chú migration (2026-08):** Realtime availability đã chuyển từ SSE sang
> **SignalR** (`AvailabilityHub` tại `/hubs/availability`, group
> `availability:show:{showId}`) theo đề án `files/refactor-sse-to-signalr-availability.md`.
> PostgreSQL NOTIFY vẫn là transport nội bộ giữa các API instance; snapshot REST
> vẫn là baseline cho initial load/reconnect/gap recovery. SSE endpoint được giữ
> song song trong cửa sổ migration (header `Deprecation: true`) và sẽ bị xóa ở
> release cleanup. Notification vẫn dùng SignalR hub riêng `/hubs/notifications`.
> Các phần còn lại của ADR này (one-way updates, snapshot recovery, heartbeat)
> vẫn đúng về nguyên tắc.

SignalR runtime/infrastructure được dùng chung với Notification (registration,
authentication, CORS và scale-out configuration), nhưng hub, group namespace,
authorization và event contract phải tách theo bounded context.

## Context

Seat availability chủ yếu là server-to-client; commands vẫn qua HTTP. Client cần
reconnect và snapshot recovery. MVP ban đầu chọn SSE vì mô hình một chiều đơn giản;
triển khai thực tế cho thấy hệ thống đã có SignalR runtime/hub và cần transport
thống nhất hơn cho reconnect và typed client contract.

## Decision

Ban đầu dùng SSE cho customer/organizer live updates ở MVP. Quyết định này nay
được supersede riêng cho availability: dùng SignalR `AvailabilityHub`, tách khỏi
`NotificationHub`. Event có resource version (và sequence nếu publisher cung cấp);
client refetch snapshot khi reconnect, phát hiện gap hoặc nhận version cũ. Scanner
hoặc collaboration hai chiều vẫn cần ADR riêng nếu có yêu cầu khác.

## Consequences

- SignalR client có automatic reconnect và strongly typed event contract; vẫn phải
  coi event là best-effort delivery.
- Cần connection limits, authorization, keep-alive, timeout và cấu hình proxy/CDN.
- PostgreSQL `NOTIFY` chỉ phát sau commit; nếu listener mất kết nối, snapshot REST
  vẫn là recovery baseline.
- Không được gộp availability vào `NotificationHub`; dùng chung runtime không có
  nghĩa là dùng chung hub hoặc payload.

## Alternatives

- SSE: transport cũ, đơn giản cho one-way updates nhưng không còn là primary cho
  availability; được giữ tạm trong compatibility window.
- WebSocket tự quản lý: linh hoạt nhưng phức tạp hơn SignalR và phải tự xử lý
  protocol/reconnect/grouping.
- Polling: fallback khi realtime lỗi, không phải primary ở hot event.

## Validation

20.000 concurrent viewers/hot show, reconnect storm, proxy/CDN behavior, mobile
network, auth expiry, SignalR group isolation, nhiều API instances, PostgreSQL
listener reconnect và snapshot gap recovery. Regression phải chứng minh
`NotificationHub` tại `/hubs/notifications` vẫn hoạt động độc lập.
