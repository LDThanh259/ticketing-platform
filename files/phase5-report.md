# Báo cáo Phase 5 — SSE Realtime Availability (ADR-011)

**Ngày:** 2026-08-24 (cập nhật lần 4 — FIX over-booking: NOT EXISTS/EPQ root cause, full suite 50/50)
**Trạng thái:** ✅ HOÀN THÀNH — 50/50 GREEN + full API build 0 warning/0 error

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

## 2. Bằng chứng test (50/50 GREEN)

### Phase 5 — 20 tests mới
| Test | Xác nhận |
|---|---|
| `AvailabilityBroadcasterTests` (4) | subscribe→nhận; khác show→không nhận; unsubscribe→channel close; nhiều payload cùng show→đủ & đúng thứ tự |
| `AvailabilityNotifyIntegrationTests` (5) | **Postgres thật, qua listener THẬT**: notify+commit→subscriber nhận; notify+rollback→**không** nhận; 500 ghế→chunk nhiều NOTIFY, nhận đủ 500; **cross-instance** A→B nhận qua Postgres; cross-instance rollback→B không nhận |
| `AvailabilityDiLifetimeTests` (6) | broadcaster Singleton (cùng instance 2 scope); notifier Scoped (khác instance); InMemory→Null; Postgres→thật |
| `SseEndpointTests` (3) | SSE headers đúng (`text/event-stream`, no-cache); format `event: connected`/`data:`; payload broadcast tới đúng show; snapshot REST trả đúng state (85 available) |
| `HoldSeats_VersionIncrementsAfterEachHold` (1) | **ADR-004**: Version tăng đúng 0→1→2→3 qua hold→release→hold (cùng ghế) |
| `HoldSeats_DeterministicLockOrder_SortsIds` (1) | **ADR-004**: gọi với ID ngược thứ tự → service sort, hold thành công (contract check) |

### Regression — 30 tests Phase 1-4 vẫn GREEN
- 5 DbConstraintViolationTests, 6 Inventory concurrency, 6 CreateHoldHandler, 5 EventPublishedConsumer, 4 RoutingOutboxPublisher, + concurrent replay

### Build
- `dotnet build Ticketing.Api.csproj` → **0 warnings, 0 errors** (toàn bộ module).

---

## 3. Xác nhận pipeline đầu-cuối qua InventoryNotifyListener THẬT (review Q1-Q2)

### Q1: Test có thực sự đi qua InventoryNotifyListener không? — **CÓ**

3 bước test (`AvailabilityNotifyIntegrationTests.Notify_AfterCommit_SubscriberReceives`):
1. **(a) Listener thật**: khởi tạo `InventoryNotifyListener` riêng (dòng 150-153), `StartAsync`, mở **connection LISTEN riêng** từ connection string (listener tự tạo `NpgsqlConnection` — không share với notifier). Vòng lặp `conn.WaitAsync(stoppingToken)` (listener dòng 49) chủ động kéo notification — đúng đặc thù Npgsql.
2. **(b) Notifier riêng biệt**: `CreateDb()` → DbContext mới → `BeginTransactionAsync` → `AvailabilityNotifier.NotifyAsync` → `COMMIT` (dòng 61-67). Notifier dùng connection **khác** trong pool (Maximum Pool Size=20).
3. **(c) Đợi có timeout**: `reader.ReadAsync(10s)` (dòng 69-70) — subscriber của `InMemoryAvailabilityBroadcaster` (duy nhất, truyền vào listener lúc khởi tạo dòng 151). Assert đúng `TargetId` + `AvailableCount`.

**Không có state share nào**: broadcaster duy nhất được truyền vào listener; không code nào khác gọi `Broadcast` trong test. Payload chỉ tới reader qua: notifier → pg_notify → Postgres → listener(WaitAsync) → `HandleNotification` → broadcast → channel → reader.

**Bằng chứng quyết định — test rollback** (`Notify_ThenRollback_SubscriberDoesNotReceive`): notifier ghi NOTIFY "thành công" (không throw), nhưng reader **KHÔNG nhận** (timeout 2s → OCE). Nếu listener không chạy/không poll đúng, cả 2 test đều timeout — nhưng test 1 nhận trong <10s và test 2 không nhận → **listener thật đang nhận NOTIFY từ commit, không nhận khi rollback**. Không thể pass giả.

### Q2: Test cross-instance — đã bổ sung (2 tests mới, PASS)

Mô phỏng đúng spec §10 — 2 cặp listener+broadcaster độc lập (giả lập 2 instance), KHÔNG share state, chỉ nối qua Postgres thật:
- `CrossInstance_NotifyFromInstanceA_SubscriberOnInstanceBReceives`: subscribe client vào broadcaster **B**, ghi NOTIFY qua transaction "instance A" → reader trên B **nhận được** payload (đi qua Postgres, không phải in-process) — assert `TargetId` + `Version`.
- `CrossInstance_RollbackOnA_NoDeliveryToB`: rollback ở A → B **không nhận** (timeout OCE).

Đây là bằng chứng cốt lõi biện minh ADR-011: NOTIFY/LISTEN hoạt động xuyên instance, không cần gọi broadcaster trực tiếp.

### Q3: Ngưỡng chunk 6000 byte — ước lượng an toàn, đã ghi nhận

Đo byte thực tế của `AvailabilityChangedPayload` (JSON camelCase):
| Variant | Bytes/item |
|---|---|
| Seat (`availableCount: null`) | **180** |
| GA (`availableCount: 150`) | **181** |

- Ngưỡng `SafeBatchTarget = 6000` → ~**33 items/chunk**; giới hạn Postgres 8000B → ~44 items/NOTIFY.
- `EstimateSize` cộng 64B overhead/item → ước tính cao hơn thực tế (~245 vs ~181) — **an toàn** nhưng **chưa benchmark tải thật**.
- Test chunk 500 ghế → nhận đủ 500 (qua ~16 chunk) xác nhận thuật toán đúng.
- **Ghi nhận Open item**: benchmark byte thật với tải sản xuất trước launch (đã có dòng trong spec §8.3 + ADR checklist).

---

## 4. Kiến trúc — luồng dữ liệu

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

## 5. Câu trả lời 3 câu hỏi về CatalogFlowIntegrationTests.cs (từ lượt trước)

1. **Thuần tuý đổi using?** — **File KHÔNG hề bị sửa.** `git diff HEAD -- file` ra trống; HEAD commit `0dce1ba` (temp) đã có sẵn `using Ticketing.Core.Contracts.IntegrationEvents;`. Việc tôi "sửa" trước đó là no-op (ghi đè bằng đúng nội dung cũ). Không đụng assertion hay logic test nào.
2. **Catalog.Tests còn build-lỗi?** — Còn nguyên 29 lỗi từ các file khác (`EventTests.cs`, `TicketTypeTests.cs` — signature `UpdateEventCommand`/`AddTicketType` lệch). File này không phải nguồn lỗi, dùng Core namespace từ Phase 0-1.
3. **Cần sửa không?** — **Không cần.** File đã đúng từ HEAD; việc liệt kê nó trong "Files thay đổi" báo cáo trước là sai lệch của tôi. Không cần revert, không cần đụng tới — Catalog.Tests xử lý toàn bộ 29 lỗi một lần bởi người phụ trách Catalog khi tới lúc.

**Kết luận:** không tồn tại thay đổi nào đối với Catalog.Tests từ Phase 4/5. Không có conflict merge tiềm năng.

---

## 6. Xác nhận ADR-004 (sort seat IDs + Version increment) — nợ kỹ thuật Phase 2

### (a) Sort deterministic lock order — **ĐÃ BỔ SUNG** (trước đây THIẾU)

`InventoryReservationService.TryHoldSeatsAsync` dòng 36 (TRƯỚC khi sửa):
```csharp
var ids = inventoryUnitIds.Distinct().ToArray();   // ← chỉ Distinct, KHÔNG sort
```
**SAU khi sửa (dòng 36-37):**
```csharp
// Sort deterministic lock order (ADR-004) — 2 request chọn ghế theo thứ tự ngược nhau
// vẫn lock cùng thứ tự → không deadlock 40P01 dưới tải cao.
var ids = inventoryUnitIds.Distinct().OrderBy(id => id).ToArray();
```
Rủi ro đã đóng: deadlock 40P01 khi 2 giỏ hàng chọn `[A,B]` vs `[B,A]` — giờ lock cùng thứ tự.

### (b) Version increment — **ĐÃ CÓ SẴN TỪ ĐẦU** ✅

`InventoryReservationService.cs` dòng 49 (không đổi):
```sql
"Version" = "Version" + 1
```
- `TryHoldSeatsAsync`: SET Version = Version + 1 ✅
- `ReleaseExpiredBatchAsync` (dòng 145): `.SetProperty(u => u.Version, u => u.Version + 1)` ✅
- **Test mới `HoldSeats_VersionIncrementsAfterEachHold`** — xác nhận chuỗi Version: 0 (seed) → 1 (hold 1) → 2 (release) → 3 (hold 2) — PASS.

### (c) Bug phát hiện — Version trong SSE payload SAI (đã fix)

`NotifySeatChangesAsync` TRƯỚC (dòng 172-178):
```csharp
expiresAt?.Ticks ?? 0   // ← Version = expiresAt.Ticks, KHÔNG phải Version cột DB!
```
Hệ quả (đúng lo lắng của review): 2 lần giữ cùng ghế cùng expiresAt → cùng Version → FE dedupe bỏ update thứ 2 — **cơ chế dedupe Phase 5 hỏng**.

**SAU khi fix:** đọc Version thật từ DB sau UPDATE (AsNoTracking query), payload.Version = giá trị cột tăng thật. Test cross-instance assert `payload.Version == received.Version` PASS.

### (d) Phát hiện pre-existing NGHIÊM TRỌNG — over-booking `CreateHold_ConcurrentSameSeat` — **ĐÃ FIX & ROOT CAUSE XÁC ĐỊNH**

**Triệu chứng:** chạy isolation → `succeeded=20/20` — 20 contender cùng giữ 1 ghế thành công (over-booking = bán 2 vé cho 1 ghế). Pre-existing: HEAD sạch cũng 20/20.

**Quá trình điều tra (loại trừ dần):**
| Giả thuyết | Kết quả test | Kết luận |
|---|---|---|
| UoW không enlist transaction | spy (connection khác) thấy 'Available' trước commit → UPDATE CÓ trong tx | ❌ sai |
| `ExecuteSqlInterpolatedAsync` tự commit | diagnostic UowTransaction → UPDATE trong tx | ❌ sai |
| `ANY(@ids)` array phá lock | scalar `@id` cũng over-book (7/20, 19/20) | ❌ sai |
| EF `SetDbConnection`/`UseTransaction` | raw NpgsqlCommand trên UoW conn/tx CŨNG over-book (4-13/20) | ❌ sai |
| `NotifySeatChangesAsync` await trong tx | bỏ notify, gọi sau commit — vẫn over-book | ❌ sai |
| `RETURNING` phá EPQ | plain UPDATE (no RETURNING) cũng over-book (7/20 ở 1/10 lần) | ❌ sai |
| **`NOT EXISTS` subquery + READ COMMITTED EPQ** | **bỏ subquery → WHERE trực tiếp → 1/20 × 10/10 lần** | ✅ **ĐÚNG** |

**ROOT CAUSE (bug Postgres kinh điển):** `UPDATE ... WHERE NOT EXISTS (subquery)` dưới READ COMMITTED — EvalPlanQual (EPQ) re-check **không re-run subquery** với tuple mới khi row bị transaction khác sửa. Kịch bản:
1. T1: UPDATE → NOT EXISTS thấy 'Available' → lock row → chưa commit
2. T2: UPDATE → NOT EXISTS thấy 'Available' (T1 chưa commit, READ COMMITTED) → cố lock row → block
3. T1: commit → unlock
4. T2: EPQ re-check — **subquery KHÔNG re-run** → T2 vẫn thấy 'Available' → **UPDATE thành công** → over-booking

**FIX:** bỏ NOT EXISTS, dùng WHERE trực tiếp trên row — EPQ re-check hoạt động đúng với điều kiện trực tiếp:
```sql
WHERE "ShowId" = @showId AND "Id" = @id
  AND ("Status" = 'Available'
       OR ("Status" = 'Held' AND "HoldExpiresAt" IS NOT NULL AND "HoldExpiresAt" <= @dbNow))
RETURNING "Id", "Version"
```

**Kèm theo (cùng đợt fix):**
1. `TryHoldSeatsAsync`/`TryHoldGaCapacityAsync` chạy **raw NpgsqlCommand trên UoW connection/transaction** (pattern giống idempotency handler) — bỏ phụ thuộc EF context enlist.
2. **Notify SAU commit** — `CreateHoldHandler` gọi `NotifySeatHoldAsync` sau `CommitAsync` (mọi await sau UPDATE trước commit đều rủi ro).
3. **GA capacity** — `TryHoldGaCapacityAsync` đọc available trên CÙNG connection UoW (bỏ `_db` context query → trước đây pool exhaustion timeout 15s dưới 300 contenders).
4. `ReserveSeatsResult` thêm `Versions` (Version mới từ RETURNING cho FE dedupe).
5. `ICrossModuleUnitOfWork : IAsyncDisposable` (dispose connection đúng).

**Verify:** `ConcurrentHoldDiagnostic` (20 contenders cùng 1 ghế) — trước 1-20/20 flaky → **sau fix 1/20 × 10/10 ổn định**. Full suite **50/50 GREEN**.

---

## 7. Checklist spec — đối chiếu

| Mục | Trạng thái |
|---|---|
| Key connection string (`ConnectionStrings:Postgres`) | ✅ dùng đúng key |
| Npgsql tham số hóa NOTIFY | ✅ `pg_notify(@channel, @payload)` — không nối chuỗi |
| nginx `proxy_buffering off` cho route SSE | ✅ `production/frontend/nginx.conf` |
| Broadcaster Singleton (test lifetime) | ✅ `AvailabilityDiLifetimeTests` |
| Chunk 8000 byte | ✅ test 500 ghế |
| Snapshot REST bù khi SSE mất | ✅ endpoint + test |
| **Cross-instance LISTEN/NOTIFY (spec §10)** | ✅ **2 tests mới** — A ghi NOTIFY, B nhận qua Postgres thật |

## 8. Open items cho Phase sau (ghi nhận, không chặn)

1. **Auth cho SSE endpoint** — spec §8.5: cần quyết định sản phẩm "khách chưa đăng nhập xem tồn kho realtime?" Hiện để **public** (EventDetailPage là public). Cần xác nhận khi có yêu cầu thật.
2. **Snapshot REST cho show 50.000 ghế** — trả toàn bộ có thể nặng; cân nhắc phân trang theo section khi có yêu cầu (ảnh hưởng FE).
3. **Giới hạn connection SSE mỗi instance** — cần benchmark trước launch sự kiện hot (đã ghi ADR Open items #7).
4. **Reconnect test thật** — test tự động reconnect (kill network) cần môi trường đặc biệt; để QA manual (đã ghi ADR bộ test bắt buộc).

> ~~5. **`CreateHold_ConcurrentSameSeat` flaky (over-booking)**~~ — **ĐÃ FIX** (xem §6d): NOT EXISTS subquery + READ COMMITTED EPQ. Bỏ subquery → WHERE trực tiếp → 1/20 ổn định.

---

## 9. Files thay đổi trong Phase 5

- `backend/src/Modules/Ticketing.Inventory/Application/AvailabilityNotifier.cs` — **mới**: notifier thật (pg_notify + chunk)
- `backend/src/Modules/Ticketing.Inventory/Application/InMemoryAvailabilityBroadcaster.cs` — **mới**: broadcaster Singleton
- `backend/src/Modules/Ticketing.Inventory/Realtime/InventoryNotifyListener.cs` — **mới**: BackgroundService LISTEN + reconnect
- `backend/src/Modules/Ticketing.Inventory/Api/InventoryEndpoints.cs` — **mới**: SSE endpoint + snapshot REST
- `backend/src/Modules/Ticketing.Inventory/InventoryModuleExtensions.cs` — register notifier/broadcaster/listener + mount
- `backend/src/Ticketing.Api/Program.cs` — `app.MapInventoryEndpoints()`
- `production/frontend/nginx.conf` — SSE block (proxy_buffering off)
- `tests/Ticketing.InventoryBooking.Tests/AvailabilityBroadcasterTests.cs` — **mới** (4 test)
- `tests/Ticketing.InventoryBooking.Tests/AvailabilityNotifyIntegrationTests.cs` — **mới** (5 test: 3 pipeline + 2 cross-instance)
- `tests/Ticketing.InventoryBooking.Tests/AvailabilityDiLifetimeTests.cs` — **mới** (6 test)
- `tests/Ticketing.InventoryBooking.Tests/SseEndpointTests.cs` — **mới** (3 test)
- `tests/Ticketing.InventoryBooking.Tests/InventoryReservationServiceTests.cs` — **thêm 2 test**: `HoldSeats_VersionIncrementsAfterEachHold` + `HoldSeats_DeterministicLockOrder_SortsIds`
- `tests/Ticketing.InventoryBooking.Tests/Ticketing.InventoryBooking.Tests.csproj` — thêm `Microsoft.AspNetCore.Mvc.Testing` + `FrameworkReference`

### Fix over-booking (đợt sửa bug §6d — ngoài Phase 5 ban đầu)

- `backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationService.cs` — bỏ `NOT EXISTS` subquery (EPQ bug) → WHERE trực tiếp; `TryHoldSeatsAsync`/`TryHoldGaCapacityAsync` chạy raw NpgsqlCommand trên UoW conn/tx; GA đọc available trên cùng connection; thêm `NotifySeatHoldAsync` (notify sau commit)
- `backend/src/Modules/Ticketing.Inventory/Application/IInventoryReservationService.cs` — signature nhận `NpgsqlConnection` + `NpgsqlTransaction`; thêm `NotifySeatHoldAsync`
- `backend/src/Modules/Ticketing.Inventory/Application/InventoryReservationResults.cs` — `ReserveSeatsResult` thêm `Versions` (Version mới từ RETURNING)
- `backend/src/Modules/Ticketing.Booking/Application/Commands/CreateHoldHandler.cs` — truyền UoW conn/tx; gọi `NotifySeatHoldAsync` SAU `CommitAsync`
- `backend/src/Ticketing.Infrastructure/Persistence/CrossModuleUnitOfWork.cs` — `ICrossModuleUnitOfWork : IAsyncDisposable`
- `tests/Ticketing.InventoryBooking.Tests/InventoryTestFixture.cs` — thêm `CreateUow()`
