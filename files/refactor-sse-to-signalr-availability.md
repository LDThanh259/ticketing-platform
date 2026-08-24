# Đề án refactor Realtime Availability: SSE → SignalR

**Trạng thái:** Draft triển khai cho agent  
**Ngày:** 2026-08-24  
**Phạm vi:** Inventory availability realtime (seat/GA bucket), không thay đổi nghiệp vụ giữ ghế, bán vé hoặc notification persistence.

## 1. Quyết định ngắn gọn

Chuyển transport public của availability từ SSE sang SignalR.

Nên **dùng chung SignalR runtime/infrastructure** với Notification (`AddSignalR`, authentication, CORS, scale-out configuration), nhưng **không dùng chung NotificationHub, group namespace hoặc event contract**.

Đề xuất:

- Giữ `NotificationHub` tại `/hubs/notifications` cho notification của user.
- Tạo `AvailabilityHub` tại `/hubs/availability` trong module Inventory.
- Group availability theo show: `availability:show:{showId}`.
- Tách interface client strongly typed: `IAvailabilityHubClient`.
- Giữ PostgreSQL `NOTIFY` làm transport nội bộ giữa API instances; thay `IAvailabilityBroadcaster` SSE bằng publisher gửi vào SignalR group.
- Giữ snapshot REST làm source để initial load, reconnect và gap recovery.
- Không đưa availability vào `Ticketing.Notification`; Notification chỉ cung cấp SignalR registration và hub của nó.

Lý do: hai tính năng có cùng cơ chế kết nối nhưng khác authorization, vòng đời, fan-out key, payload, retry semantics và ownership. Dùng chung hub sẽ tạo coupling và nguy cơ client gọi nhầm method/group.

## 2. Hiện trạng đã xác nhận

### Inventory

- `AvailabilityNotifier` phát JSON qua PostgreSQL channel `inventory_availability` trong transaction.
- `InventoryNotifyListener` chạy background, LISTEN trên connection riêng, reconnect sau 5 giây.
- `InMemoryAvailabilityBroadcaster` singleton giữ subscription theo `ShowId`.
- `InventoryEndpoints` cung cấp:
  - `GET /api/inventory/shows/{showId}/availability` — snapshot.
  - `GET /api/inventory/shows/{showId}/availability-stream` — SSE.
- Payload hiện tại: `ShowId`, `TargetType`, `TargetId`, `NewStatus`, `AvailableCount`, `Version`.

### Notification

- `NotificationModuleExtensions` gọi `services.AddSignalR()`.
- `NotificationHub` tại `/hubs/notifications`, `[Authorize]`, client gọi `RegisterUser()` để vào group user id lấy từ claims.
- `Program` map `app.MapHub<NotificationHub>("/hubs/notifications")`.
- `ISignalRNotificationService` gửi notification tới user group.

## 3. Kiến trúc đích

```text
Inventory write transaction
        │
        ├─ pg_notify(inventory_availability)  [chỉ commit mới deliver]
        │
        ▼
InventoryNotifyListener (mỗi API instance)
        │
        ▼
IAvailabilityRealtimePublisher
        │
        ▼
IHubContext<AvailabilityHub, IAvailabilityHubClient>
        │
        ▼
availability:show:{showId} group trên instance hiện tại
        │
        ▼
Browser SignalR client
        │ mất kết nối / nghi ngờ gap
        ▼
GET snapshot REST → apply snapshot → reconnect/resubscribe
```

Trong deployment nhiều instance, `PostgreSQL NOTIFY` vẫn fan-out tới listener của mọi instance. Mỗi instance chỉ gửi tới các SignalR connections đang nằm trên instance đó. Không được giả định group state nằm trong memory dùng chung.

## 4. Contract bắt buộc

### Hub

`AvailabilityHub : Hub<IAvailabilityHubClient>`.

- Route: `/hubs/availability`.
- `[Authorize]` nếu trang chọn ghế yêu cầu đăng nhập; nếu product cho phép guest thì phải có policy riêng và không dùng identity user để authorize show.
- Không cho client tự truyền `showId` vào group mà không kiểm tra quyền/trạng thái public của show.
- Method tối thiểu: `SubscribeShow(Guid showId)`, `UnsubscribeShow(Guid showId)`.
- Group name chỉ tạo từ server: `availability:show:{showId:N}`.
- `SubscribeShow` phải idempotent.
- `OnDisconnectedAsync` không cần tự remove từng group nếu SignalR đã cleanup, nhưng phải dọn mọi state phụ nếu có.

### Client event

```csharp
public interface IAvailabilityHubClient
{
    Task AvailabilityChanged(AvailabilityChangedMessage message);
    Task AvailabilityBatch(AvailabilityChangedBatchMessage message);
}
```

Khuyến nghị chỉ dùng một event batch để giảm overhead:

```json
{
  "showId": "guid",
  "sequence": 123,
  "changes": [
    {
      "targetType": "Seat",
      "targetId": "guid",
      "newStatus": "Held",
      "availableCount": null,
      "version": 7
    }
  ]
}
```

`sequence` là số thứ tự monotonic theo show trên từng logical publisher nếu triển khai được. Client không được coi event là durable; nếu sequence bị thiếu hoặc version giảm, fetch snapshot.

### Snapshot

Giữ endpoint snapshot. Có thể đổi tên SSE endpoint thành deprecated nhưng không xóa ngay:

- Phase migration: SignalR + SSE cùng hoạt động.
- Sau khi frontend chuyển hoàn toàn và quan sát đủ thời gian: trả `410 Gone` hoặc xóa SSE theo release riêng.
- Snapshot response phải có `snapshotVersion`/`serverTime` nếu cần kiểm tra gap; đây là optional nhưng được khuyến nghị.

## 5. Thay đổi code theo thứ tự

### Bước A — contract và publisher

1. Đổi comment `SSE` trong `IAvailabilityNotifier`, payload và module docs thành `realtime transport`.
2. Tạo `AvailabilityChangedBatchMessage` ở `Inventory/Realtime`.
3. Tạo `IAvailabilityRealtimePublisher` với API gửi theo show/group.
4. Implement `SignalRAvailabilityPublisher` dùng:

```csharp
IHubContext<AvailabilityHub, IAvailabilityHubClient>
```

5. Publisher phải log `showId`, số change, instance/correlation id; không log payload nhạy cảm.
6. `InventoryNotifyListener` gọi publisher thay `IAvailabilityBroadcaster`.
7. Không gửi SignalR trực tiếp trước commit. PostgreSQL `NOTIFY` tiếp tục bảo đảm notification chỉ xuất hiện sau commit.

### Bước B — hub và registration

1. Tạo `Api/Hubs/AvailabilityHub.cs` trong Inventory.
2. Đăng ký `AddSignalR` ở composition root dùng chung; không gọi thêm lần nữa trong Inventory nếu ASP.NET Core đã có registration.
3. Map `/hubs/availability` cạnh `/hubs/notifications` trong `Ticketing.Api/Program.cs`.
4. Đăng ký publisher singleton nếu chỉ giữ `IHubContext`; listener là hosted service.
5. Nếu Notification module có `AddSignalR`, giữ registration đó nhưng đưa comment/extension thành shared realtime infrastructure ở bước refactor sau; không chuyển ownership của hub.

### Bước C — compatibility và frontend

1. Thêm SignalR client, cấu hình `accessTokenFactory` theo cơ chế bearer hiện tại.
2. `start()` với automatic reconnect: delay `[0, 2s, 5s, 10s, 30s]`.
3. Sau `onreconnected`, gọi snapshot rồi `SubscribeShow` lại.
4. Khi nhận event, bỏ qua change có `version <= localVersion[targetId]`.
5. Khi event malformed, sequence gap hoặc server báo resync: fetch snapshot.
6. Chỉ unsubscribe show cũ sau khi subscribe show mới thành công để tránh khoảng trống khi đổi show.

## 6. Authorization và an toàn

- Hub phải dùng cùng authentication scheme với API; test token thiếu, token hết hạn, token sai audience.
- Không nhận `userId` từ client để định danh subscription.
- Validate `showId` tồn tại và public/được phép xem trước khi add group.
- Không dùng `NotificationHub` để phát availability.
- Không broadcast từ HTTP internal controller; nguồn phát duy nhất là listener sau PostgreSQL NOTIFY.
- Giới hạn batch size và kích thước message; SignalR không thay thế giới hạn 8000 bytes của PostgreSQL NOTIFY.
- Với nhiều instance/scale-out, nếu sau này bỏ PostgreSQL NOTIFY phải bổ sung backplane hoặc Azure SignalR; không dùng static dictionary để đồng bộ instance.

## 7. Test plan bắt buộc

### Unit tests

`AvailabilityHubTests`:

- `SubscribeShow_AddsConnectionToExpectedGroup`.
- `SubscribeShow_IsIdempotent`.
- `SubscribeShow_RejectsUnauthorizedOrUnknownShow`.
- `UnsubscribeShow_RemovesConnectionFromExpectedGroup`.
- group name không chứa user input ngoài show GUID chuẩn hóa.

`SignalRAvailabilityPublisherTests` với mock `IHubContext`:

- gửi đúng group cho từng show.
- batch nhiều change cùng show thành một message nếu contract chọn batch.
- không gửi khi danh sách rỗng.
- giữ đúng `Version`, `AvailableCount`, `TargetType`.
- lỗi gửi được log/propagate theo policy, không làm rollback transaction đã commit.

`InventoryNotifyListenerTests`:

- deserialize batch hợp lệ và gọi publisher.
- payload JSON lỗi không làm process chết.
- reconnect sau lỗi connection.
- cancellation dừng listener.

### Integration tests với Postgres thật

- `Commit_EmitsAvailabilitySignalRMessage`.
- `Rollback_DoesNotEmitAvailabilityMessage`.
- `HoldReleaseSell_EmitOnlyCommittedChanges`.
- `MultiSeatFailure_RollsBackAllSeats_AndEmitsNothing`.
- `ConcurrentSameSeat_OnlyOneHoldSucceeds` — lặp tối thiểu 20 runs, không dùng chỉ một lần chạy.
- `GaDemandExceedsCapacity` — 200/300 contenders với capacity 100, lặp 20 runs.
- listener nhận notification từ transaction khác.
- listener reconnect không làm duplicate subscription/publisher.

### Hub protocol tests

Dùng `TestServer`/in-memory SignalR client nếu khả dụng:

- negotiate/connect đúng endpoint.
- event chỉ tới đúng show group, không tới show khác.
- hai connection cùng show cùng nhận event.
- disconnect/reconnect và resubscribe nhận được event mới.
- notification user vẫn hoạt động độc lập tại `/hubs/notifications`.

### Frontend/E2E tests

- initial snapshot trước khi render ghế.
- hold của tab A cập nhật tab B.
- mất mạng → reconnect → snapshot → không còn trạng thái stale.
- version cũ đến sau version mới không ghi đè.
- đổi show liên tục không nhận event của show cũ.
- 100+ connections cùng show không làm treo HTTP snapshot.

### Regression

- toàn bộ Notification hub tests.
- auth/CORS tests.
- snapshot REST tests.
- toàn bộ inventory booking concurrency tests.
- build production không warning mới liên quan SignalR.

## 8. Observability và rollout

Metrics tối thiểu:

- active SignalR connections theo hub.
- active subscriptions theo show.
- publisher messages/changes, failed sends.
- listener reconnect count và notification parse errors.
- snapshot resync count, reconnect count.
- event-to-client latency nếu có timestamp.

Rollout:

1. Deploy server có SignalR availability và giữ SSE.
2. Bật frontend SignalR bằng feature flag.
3. So sánh số lượng change, resync và lỗi giữa hai transport; không phát đôi business event.
4. Khi ổn định, chuyển mặc định sang SignalR.
5. Deprecate SSE sau ít nhất một release; xóa broadcaster/SSE endpoint ở release kế tiếp.

## 9. Definition of Done

- Có `AvailabilityHub` riêng, route và group namespace riêng.
- NotificationHub hiện tại không bị đổi contract.
- PostgreSQL NOTIFY vẫn chỉ phát sau commit và listener có reconnect.
- Không còn dependency runtime của availability vào `IAvailabilityBroadcaster`/SSE sau cleanup phase.
- Snapshot REST và resync hoạt động.
- Tất cả test bắt buộc ở mục 7 pass; concurrency test lặp đủ số lần.
- Có log/metrics và tài liệu rollback về SSE trong thời gian migration.
- Không dùng SignalR để thay thế cơ chế đảm bảo tồn kho; SignalR chỉ là delivery realtime, database transaction mới là source of truth.

## 10. Các quyết định không được tự ý thay đổi

- Không gộp AvailabilityHub vào NotificationHub.
- Không gọi `Clients.Group` trước khi transaction commit.
- Không bỏ snapshot REST vì SignalR có automatic reconnect.
- Không coi event realtime là durable hoặc exactly-once.
- Không thay PostgreSQL NOTIFY bằng in-memory event bus nếu deployment có nhiều API instance.
