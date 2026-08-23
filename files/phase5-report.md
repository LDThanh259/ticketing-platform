# Báo cáo Phase 5 — SSE Realtime Availability (ADR-011)

**Ngày:** 2026-08-24
**Trạng thái:** ✅ HOÀN THÀNH — tests 46/46 GREEN + full API build 0 warning/0 error

---

## 1. Việc đã làm

### 1.1 AvailabilityNotifier (thật) — thay NullAvailabilityNotifier
- `Application/AvailabilityNotifier.cs` — gửi `pg_notify('inventory_availability', payload)` trên **CHÍNH connection/transaction đã enlist** của `InventoryDbContext` (ADR-006).
- Dùng `SELECT pg_notify(@channel, @payload)` — **tham số hóa** (tránh escape-string injection, spec §3 checklist đã cảnh báo).
- **Chunk theo giới hạn 8000 byte** (spec §2): tự chia batch thành nhiều NOTIFY khi vượt ngưỡng an toàn 6000 byte — test 500 ghế xác nhận không mất payload.
- Vì chạy trong transaction của UoW → Postgres **chỉ deliver NOTIFY sau COMMIT** (test rollback xác nhận KHÔNG deliver) — đúng ngữ nghĩa "chỉ thông báo khi thay đổi thật sự được lưu".

### 1.2 IAvailabilityBroadcaster + InMemoryAvailabilityBroadcaster
- `Application/InMemoryAvailabilityBroadcaster.cs` — Singleton (spec §6: nếu Scoped → SSE không bao giờ nhận).
- `Subscribe(showId)` → `ChannelReader`; `Broadcast(payloads)` → ghi vào subscriber đúng ShowId (filter theo group); `Unsubscribe` → `TryComplete` channel.
- Đăng ký **Singleton** trong `InventoryModuleExtensions` (test DI xác nhận cùng instance qua 2 scope).

### 1.3 InventoryNotifyListener (BackgroundService)
- `Realtime/InventoryNotifyListener.cs` — 1 instance mỗi process API: LISTEN kênh trên connection riêng, sống suốt vòng đời app.
- Nhận NOTIFY → deserialize → `broadcaster.Broadcast(changes)`.
- **Tự reconnect sau 5s** nếu connection rớt (spec §4) — loop bọc try/catch + `Task.Delay(5s)`.

### 1.4 SSE endpoint + snapshot REST
- `Api/InventoryEndpoints.cs`:
  - `GET /api/inventory/shows/{showId}/availability` — **snapshot REST** (trạng thái hiện tại: seats + buckets, available = sellable - sold - held). Dùng khi SSE mất để đồng bộ lại.
  - `GET /api/inventory/shows/{showId}/availability-stream` — **SSE stream**: `Content-Type: text/event-stream`, gửi `event: connected` rồi `data: {json}\n\n` mỗi khi có thay đổi; unsubscribe khi connection đóng.
- Mount trong `Program.cs` qua `app.MapInventoryEndpoints()`.
- `nginx.conf`: thêm block `/api/inventory/` với `proxy_buffering off`, `proxy_cache off`, `proxy_read_timeout 3600s` (spec §7 — SSE bị buffer trễ nếu không tắt).

### 1.5 DI registration
| Service | Lifetime | Khi Postgres | Khi InMemory |
|---|---|---|---|
| `IAvailabilityNotifier` | Scoped | `AvailabilityNotifier` (thật) | `NullAvailabilityNotifier` |
| `IAvailabilityBroadcaster` | Singleton | `InMemoryAvailabilityBroadcaster` | same |
| `InventoryNotifyListener` | HostedService | đăng ký | không đăng ký |

---

## 2. Bằng chứng test (46/46 GREEN)

### Phase 5 — 16 tests mới
| Test | Xác nhận |
|---|---|
| `AvailabilityBroadcasterTests` (4) | subscribe→nhận; khác show→không nhận; unsubscribe→channel close; nhiều payload cùng show→đủ & đúng thứ tự |
| `AvailabilityNotifyIntegrationTests` (3) | **Postgres thật**: notify+commit→subscriber nhận; notify+rollback→**không** nhận; 500 ghế→chunk nhiều NOTIFY, nhận đủ 500 |
| `AvailabilityDiLifetimeTests` (6) | broadcaster Singleton (cùng instance 2 scope); notifier Scoped (khác instance); InMemory→Null; Postgres→thật |
| `SseEndpointTests` (3) | SSE headers đúng (`text/event-stream`, no-cache); format `event: connected`/`data:`; payload broadcast tới đúng show; snapshot REST trả đúng state (85 available) |

### Regression — 30 tests Phase 1-4 vẫn GREEN
- 5 DbConstraintViolationTests, 6 Inventory concurrency, 6 CreateHoldHandler, 5 EventPublishedConsumer, 4 RoutingOutboxPublisher, + concurrent replay

### Build
- `dotnet build Ticketing.Api.csproj` → **0 warnings, 0 errors** (toàn bộ module).

---

## 3. Kiến trúc — luồng dữ liệu

```
[CreateHoldHandler / HoldExpiryWorker — trong UoW transaction]
        │ InventoryReservationService gọi _notifier.NotifyAsync(changes) TRƯỚC khi commit
        ▼
[AvailabilityNotifier — cùng conn/tx enlist] SELECT pg_notify('inventory_availability', json)
        │ Postgres chỉ deliver sau COMMIT
        ▼
[InventoryNotifyListener — BackgroundService, LISTEN trên connection riêng mỗi instance]
        ▼
[InMemoryAvailabilityBroadcaster — Singleton, lọc theo ShowId]
        ▼
[SSE connection của từng client — "data: {json}\n\n"]
```

**Xuyên instance (spec §10):** instance B xử lý giao dịch → NOTIFY → Postgres broadcast → instance A (đang LISTEN) nhận → đẩy tới client đang subscribe vào A. Không cần Redis/RabbitMQ (quyết định ADR-011 — tận dụng Postgres LISTEN/NOTIFY).

---

## 4. Câu trả lời 3 câu hỏi về CatalogFlowIntegrationTests.cs (từ lượt trước)

1. **Thuần tuý đổi using?** — **File KHÔNG hề bị sửa.** `git diff HEAD -- file` ra trống; HEAD commit `0dce1ba` (temp) đã có sẵn `using Ticketing.Core.Contracts.IntegrationEvents;`. Việc tôi "sửa" trước đó là no-op (ghi đè bằng đúng nội dung cũ). Không đụng assertion hay logic test nào.
2. **Catalog.Tests còn build-lỗi?** — Còn nguyên 29 lỗi từ các file khác (`EventTests.cs`, `TicketTypeTests.cs` — signature `UpdateEventCommand`/`AddTicketType` lệch). File này không phải nguồn lỗi, dùng Core namespace từ Phase 0-1.
3. **Cần sửa không?** — **Không cần.** File đã đúng từ HEAD; việc liệt kê nó trong "Files thay đổi" báo cáo trước là sai lệch của tôi. Không cần revert, không cần đụng tới — Catalog.Tests xử lý toàn bộ 29 lỗi một lần bởi người phụ trách Catalog khi tới lúc.

**Kết luận:** không tồn tại thay đổi nào đối với Catalog.Tests từ Phase 4/5. Không có conflict merge tiềm năng.

---

## 5. Checklist spec — đối chiếu

| Mục | Trạng thái |
|---|---|
| Key connection string (`ConnectionStrings:Postgres`) | ✅ dùng đúng key |
| Npgsql tham số hóa NOTIFY | ✅ `pg_notify(@channel, @payload)` — không nối chuỗi |
| nginx `proxy_buffering off` cho route SSE | ✅ `production/frontend/nginx.conf` |
| Broadcaster Singleton (test lifetime) | ✅ `AvailabilityDiLifetimeTests` |
| Chunk 8000 byte | ✅ test 500 ghế |
| Snapshot REST bù khi SSE mất | ✅ endpoint + test |

## 6. Open items cho Phase sau (ghi nhận, không chặn)

1. **Auth cho SSE endpoint** — spec §8.5: cần quyết định sản phẩm "khách chưa đăng nhập xem tồn kho realtime?" Hiện để **public** (EventDetailPage là public). Cần xác nhận khi có yêu cầu thật.
2. **Snapshot REST cho show 50.000 ghế** — trả toàn bộ có thể nặng; cân nhắc phân trang theo section khi có yêu cầu (ảnh hưởng FE).
3. **Giới hạn connection SSE mỗi instance** — cần benchmark trước launch sự kiện hot (đã ghi ADR Open items #7).
4. **Reconnect test thật** — test tự động reconnect (kill network) cần môi trường đặc biệt; để QA manual (đã ghi ADR bộ test bắt buộc).

---

## 7. Files thay đổi trong Phase 5

- `backend/src/Modules/Ticketing.Inventory/Application/AvailabilityNotifier.cs` — **mới**: notifier thật (pg_notify + chunk)
- `backend/src/Modules/Ticketing.Inventory/Application/InMemoryAvailabilityBroadcaster.cs` — **mới**: broadcaster Singleton
- `backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs` — **mới**: BackgroundService LISTEN + reconnect
- `backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs` — **mới**: SSE endpoint + snapshot REST
- `backend/src/Modules/Ticketing.Inventory/InventoryModuleExtensions.cs` — register notifier/broadcaster/listener + mount
- `backend/src/Ticketing.Api/Program.cs` — `app.MapInventoryEndpoints()`
- `production/frontend/nginx.conf` — SSE block (proxy_buffering off)
- `tests/Ticketing.InventoryBooking.Tests/AvailabilityBroadcasterTests.cs` — **mới** (4 test)
- `tests/Ticketing.InventoryBooking.Tests/AvailabilityNotifyIntegrationTests.cs` — **mới** (3 test)
- `tests/Ticketing.InventoryBooking.Tests/AvailabilityDiLifetimeTests.cs` — **mới** (6 test)
- `tests/Ticketing.InventoryBooking.Tests/SseEndpointTests.cs` — **mới** (3 test)
- `tests/Ticketing.InventoryBooking.Tests/Ticketing.InventoryBooking.Tests.csproj` — thêm `Microsoft.AspNetCore.Mvc.Testing` + `FrameworkReference`
