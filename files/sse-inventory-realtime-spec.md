# Thiết kế chi tiết — Realtime Availability qua SSE

**Ngày:** 2026-08-23
**Trạng thái:** Design baseline, chưa code
**Phạm vi:** `Ticketing.Inventory` (publisher + SSE endpoint), `Ticketing.Api` (mount route), `Infra` (nginx config)
**Điểm nối tiếp:** ADR-006 (transaction), §11 baseline "Booking consistency và chống overbooking"

> ⚠️ Nhãn **[GIẢ ĐỊNH]** = chưa xác nhận với code thật, theo đúng quy ước các tài liệu trước.

---

## ADR-011: Realtime availability dùng SSE, publisher là Inventory, không dùng chung SignalR của Notification

**Quyết định:**
- SSE là kênh **riêng, công khai (public), một chiều (server→client)**, chỉ phát tín hiệu "tồn kho thay đổi" — khác mục đích với SignalR của Notification (thông báo cá nhân hóa, cần auth theo user, 2 chiều tiềm năng).
- **Inventory là publisher duy nhất** — nơi duy nhất biết chính xác trạng thái Available/Held/Sold vừa đổi.
- SSE endpoint **đặt trong `Ticketing.Inventory`**, mount vào `Ticketing.Api` qua extension method, không đặt ở Notification hay MapDefinition.
- Cơ chế fan-out giữa các instance (khi scale nhiều instance API): dùng **Postgres `LISTEN/NOTIFY`** cho v1 — không cần thêm hạ tầng mới (Redis/RabbitMQ), tận dụng đặc tính NOTIFY chỉ được deliver **sau khi transaction commit thành công** (tự động đúng ngữ nghĩa, không cần outbox riêng cho kênh này).

**Lý do không dùng RabbitMQ dù đã có sẵn:** RabbitMQ trong hệ thống hiện "chưa bật full" theo mô tả — dùng LISTEN/NOTIFY tránh phụ thuộc thêm vào phần hạ tầng chưa ổn định, và đủ đáp ứng quy mô MVP. Ghi nhận rõ đây là quyết định có thể đổi khi benchmark cho thấy cần (xem Open items).

**Đánh đổi chấp nhận:** Postgres LISTEN/NOTIFY có giới hạn (payload ≤ 8000 byte, không đảm bảo delivery nếu connection LISTEN bị đứt giữa chừng — chấp nhận được vì SSE vốn là kênh **best-effort**, không phải nguồn sự thật; client luôn có thể gọi lại snapshot REST để đồng bộ lại).

---

## 1. Kiến trúc tổng thể

```
[Transaction Hold/Release/Sell trong Inventory]
        │ (trong cùng transaction, ngay trước COMMIT)
        ▼
   NOTIFY inventory_availability, '<json payload>'
        │ (Postgres tự deliver sau khi COMMIT thành công)
        ▼
[Mỗi instance API có 1 InventoryNotifyListener (BackgroundService)]
   LISTEN inventory_availability  (1 connection riêng, sống suốt vòng đời app)
        │ nhận payload
        ▼
[IAvailabilityBroadcaster — in-memory, theo instance đó]
   tra cứu danh sách SSE connection đang mở, lọc theo ShowId
        │
        ▼
[SSE connection của từng client browser đang mở EventSource]
   ghi "data: {...}\n\n" vào response stream
        │
        ▼
[FE — EventSource.onmessage] cập nhật UI ghế/GA
```

**Vì sao NOTIFY đặt ngay trong transaction Inventory, không qua outbox:** Đây là kênh best-effort, không cần retry/dead-letter như outbox (nếu 1 client SSE lỡ mất 1 sự kiện, FE tự phục hồi bằng snapshot REST — xem mục 4). Outbox vẫn giữ nguyên vai trò cho các consumer cần đảm bảo delivery (Payment, Ticketing) — **không thay thế outbox bằng NOTIFY cho các luồng đó.**

---

## 2. Payload contract

```csharp
namespace Ticketing.Inventory.Realtime;

public record AvailabilityChangedPayload(
    Guid ShowId,
    string TargetType,          // "Bucket" | "Seat"
    Guid TargetId,               // BucketId hoặc InventoryUnitId
    string NewStatus,            // cho Seat: "Available"|"Held"|"Sold"|"Blocked"
    int? AvailableCount,         // cho Bucket: available mới; null nếu TargetType = Seat
    long Version                 // xmin/version của row — dùng cho FE dedupe nếu nhận trùng
);
```

> ⚠️ **[GIẢ ĐỊNH]** Giới hạn 8000 byte của NOTIFY khiến payload **không được gộp nhiều seat trong 1 message** nếu 1 giao dịch giữ 50 ghế cùng lúc — cần phát **N message riêng** (mỗi seat 1 NOTIFY) hoặc **gộp thành 1 message dạng mảng nếu chắc chắn dưới giới hạn** (ước tính: mỗi seat ~80-100 byte JSON → an toàn cho gộp tới ~60-70 seat/message). Đề xuất: gộp theo batch, nếu batch vượt ngưỡng ước tính thì tự động chia nhỏ. Cần benchmark thực tế kích thước JSON trước khi chốt ngưỡng chính xác.

---

## 3. Publisher — nơi gọi NOTIFY

```csharp
// Ticketing.Inventory/Infrastructure/AvailabilityNotifier.cs
public interface IAvailabilityNotifier
{
    // Gọi trên connection/transaction đã enlist (giống IInventoryReservationService — ADR-006)
    Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken ct);
}

public class AvailabilityNotifier : IAvailabilityNotifier
{
    public async Task NotifyAsync(IReadOnlyList<AvailabilityChangedPayload> changes, NpgsqlConnection connection, NpgsqlTransaction tx, CancellationToken ct)
    {
        foreach (var batch in ChunkBySafeSize(changes))   // tự chia nhỏ theo giới hạn 8000 byte
        {
            var json = JsonSerializer.Serialize(batch);
            await using var cmd = new NpgsqlCommand($"NOTIFY inventory_availability, '{EscapeSql(json)}'", connection, tx);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
```

Gọi `NotifyAsync` ngay sau khi `TryHoldSeatsAsync`/`TryHoldGaCapacityAsync`/`MarkSoldAsync`/`ReleaseExpiredBatchAsync` cập nhật xong, **trước khi transaction cha commit** (do `HoldCreationHandler`/`HoldExpiryWorker` điều phối, giống cách `ICrossModuleUnitOfWork` đã điều phối Inventory+Booking).

> ⚠️ **[GIẢ ĐỊNH]** `EscapeSql` tự viết — thực tế nên dùng tham số hóa qua `NpgsqlParameter` thay vì nối chuỗi trực tiếp để tránh injection, dù payload là JSON do server tự sinh (không phải input người dùng) nên rủi ro thấp nhưng vẫn nên làm đúng chuẩn. Cần kiểm tra Npgsql có hỗ trợ parameterized `NOTIFY` hay bắt buộc phải nối chuỗi (đây là hạn chế đã biết của giao thức LISTEN/NOTIFY ở nhiều driver) — nếu bắt buộc nối chuỗi, dùng `JsonSerializer` (không cho phép ký tự đơn lẻ ngoài JSON) coi như đủ an toàn, nhưng cần review kỹ trước khi merge.

---

## 4. Listener — 1 BackgroundService mỗi instance

```csharp
// Ticketing.Inventory/Realtime/InventoryNotifyListener.cs
public class InventoryNotifyListener(
    IConfiguration configuration,
    IAvailabilityBroadcaster broadcaster,
    ILogger<InventoryNotifyListener> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var conn = new NpgsqlConnection(configuration.GetConnectionString("Default")); // ⚠️ [GIẢ ĐỊNH] key connection string
                await conn.OpenAsync(stoppingToken);
                conn.Notification += (_, e) =>
                {
                    var payload = JsonSerializer.Deserialize<List<AvailabilityChangedPayload>>(e.Payload);
                    if (payload is not null) broadcaster.Broadcast(payload);
                };

                await using (var cmd = new NpgsqlCommand("LISTEN inventory_availability", conn))
                    await cmd.ExecuteNonQueryAsync(stoppingToken);

                // Npgsql cần poll để nhận notification khi không có query khác đang chạy
                while (!stoppingToken.IsCancellationRequested)
                {
                    await conn.WaitAsync(stoppingToken);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Inventory notify listener connection lost, reconnecting in 5s");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
```

**Rủi ro đã biết:** nếu connection LISTEN bị rớt (network blip), mọi NOTIFY xảy ra trong khoảng thời gian mất kết nối **sẽ bị mất vĩnh viễn** (không có buffer/replay ở tầng Postgres cho NOTIFY). Đây là lý do bắt buộc phải có snapshot REST (mục 5) để FE tự phục hồi — không được coi SSE là nguồn đảm bảo.

---

## 5. Snapshot REST — bắt buộc đi kèm SSE

```
GET /api/inventory/shows/{showId}/availability
```
Trả toàn bộ trạng thái hiện tại (không phân trang cho GA, có thể cần phân trang/nén cho seat-map nếu show có hàng chục nghìn ghế — xem Open items):

```csharp
public record AvailabilitySnapshotResponse(
    IReadOnlyList<BucketAvailability> Buckets,
    IReadOnlyList<SeatAvailability> Seats
);
public record BucketAvailability(Guid BucketId, int Available, long Version);
public record SeatAvailability(Guid InventoryUnitId, string Status, long Version);
```

**Quy trình FE bắt buộc (ghi rõ trong tài liệu FE integration, không phải chỉ để agent backend biết):**
1. Gọi snapshot REST trước → render UI ban đầu
2. Mở `EventSource` tới `/availability-stream` → áp delta lên trên state đã có
3. Nếu `EventSource.onerror` (mất kết nối) → khi reconnect thành công, **gọi lại snapshot REST**, không cố gắng "vá" delta bị thiếu

---

## 6. SSE endpoint

```csharp
// Ticketing.Inventory/InventoryModuleExtensions.cs — mount vào Ticketing.Api
public static void MapInventorySseEndpoints(this IEndpointRouteBuilder app)
{
    app.MapGet("/api/inventory/shows/{showId:guid}/availability-stream",
        async (Guid showId, HttpContext ctx, IAvailabilityBroadcaster broadcaster, CancellationToken ct) =>
    {
        ctx.Response.Headers.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";   // quan trọng — xem mục 7 (nginx)

        var channel = broadcaster.Subscribe(showId);
        try
        {
            await ctx.Response.WriteAsync("retry: 3000\n\n", ct);  // gợi ý reconnect 3s nếu mất kết nối
            await foreach (var payload in channel.ReadAllAsync(ct))
            {
                var json = JsonSerializer.Serialize(payload);
                await ctx.Response.WriteAsync($"data: {json}\n\n", ct);
                await ctx.Response.Body.FlushAsync(ct);
            }
        }
        finally
        {
            broadcaster.Unsubscribe(showId, channel);
        }
    })
    .RequireCors("Frontend");   // ⚠️ [GIẢ ĐỊNH] tên CORS policy — xác nhận theo Program.cs thật, đã có CORS cho localhost:5173
    // Endpoint public, không cần auth policy — nhưng cần xác nhận yêu cầu nghiệp vụ: có bắt buộc login mới xem tồn kho realtime không?
}
```

`IAvailabilityBroadcaster` dùng `System.Threading.Channels.Channel<T>` per-subscription, key theo `ShowId`:

```csharp
public interface IAvailabilityBroadcaster
{
    ChannelReader<AvailabilityChangedPayload> Subscribe(Guid showId);
    void Unsubscribe(Guid showId, ChannelReader<AvailabilityChangedPayload> reader);
    void Broadcast(IReadOnlyList<AvailabilityChangedPayload> payloads);
}
```

> ⚠️ **[GIẢ ĐỊNH]** Đăng ký `IAvailabilityBroadcaster` là **Singleton** (bắt buộc — phải sống xuyên suốt nhiều request/connection), khác hẳn convention Scoped của `ICrossModuleUnitOfWork` — cần review kỹ khi viết DI registration để không nhầm lifetime, lỗi này rất dễ mắc và khó phát hiện (mỗi request sẽ có 1 broadcaster riêng, SSE sẽ không bao giờ nhận được message).

---

## 7. Hạ tầng — nginx cần cấu hình lại (KHÔNG được bỏ qua)

SSE là HTTP response **giữ mở vô thời hạn** — nginx mặc định buffer response, sẽ khiến client không nhận được data cho tới khi buffer đầy hoặc connection đóng (phá hỏng hoàn toàn mục đích realtime). Cần thêm vào `nginx` config cho đúng route:

```nginx
location /api/inventory/shows/ {
    proxy_pass http://backend;
    proxy_buffering off;
    proxy_cache off;
    proxy_read_timeout 24h;      # SSE giữ kết nối rất lâu, timeout mặc định sẽ ngắt giữa chừng
    chunked_transfer_encoding off;
}
```

> ⚠️ **[GIẢ ĐỊNH]** Chưa xác nhận file nginx config thật (`production/infra` hay đâu đó) — đây là điểm **dễ bị bỏ sót nhất** vì không phải lỗi code, chỉ xuất hiện khi test qua nginx thật (dev chạy trực tiếp Kestrel sẽ không thấy vấn đề). Bắt buộc thêm vào checklist QA trước khi coi tính năng "xong".

---

## 8. Giới hạn cần biết trước khi launch (Open items)

| # | Giới hạn | Ảnh hưởng | Hướng xử lý khi cần |
|---|---|---|---|
| 1 | 1 client = 1 HTTP connection giữ mở lâu dài → tốn thread/connection pool ở server khi nhiều người xem cùng 1 show hot | Có thể giới hạn số connection đồng thời mỗi instance | Scale ngang thêm instance, hoặc cân nhắc chuyển sang WebSocket/SignalR nếu số lượng vượt ngưỡng benchmark |
| 2 | Postgres LISTEN/NOTIFY không đảm bảo delivery khi listener mất kết nối | Client có thể miss 1 vài update | Đã có snapshot REST bù lại (mục 5) — chấp nhận được cho v1 |
| 3 | Payload NOTIFY giới hạn 8000 byte | Giao dịch giữ rất nhiều ghế cùng lúc phải chia nhiều NOTIFY | Đã xử lý bằng chunk (mục 2), cần benchmark ngưỡng byte thật |
| 4 | Snapshot REST cho show 50.000 ghế trả về 1 lần có thể nặng | Chậm lần load đầu, tốn băng thông | Cân nhắc chỉ trả trạng thái theo Section đang hiển thị (phân trang theo section) thay vì toàn bộ show — quyết định này ảnh hưởng cả FE, cần bàn thêm khi có yêu cầu thật |
| 5 | Chưa xác nhận yêu cầu nghiệp vụ: khách chưa đăng nhập có được xem tồn kho realtime không | Ảnh hưởng có cần auth cho endpoint SSE không | Cần xác nhận với sản phẩm — hiện đề xuất để public vì trang xem sự kiện (`EventDetailPage`) là public |

---

## 9. Checklist đối chiếu trước khi implement

- [ ] Xác nhận key connection string thật trong `appsettings.json`
- [ ] Xác nhận tên CORS policy thật cho phép `localhost:5173`/domain FE production
- [ ] Xác nhận Npgsql có hỗ trợ tham số hóa `NOTIFY` hay bắt buộc nối chuỗi — review kỹ đoạn `EscapeSql`
- [ ] Xác nhận vị trí file nginx config thật, thêm đúng block `proxy_buffering off` cho route SSE
- [ ] Xác nhận có cần auth cho endpoint SSE không (business quyết định, không phải kỹ thuật)
- [ ] Benchmark kích thước JSON thực tế của `AvailabilityChangedPayload` để chốt ngưỡng chunk theo giới hạn 8000 byte
- [ ] Xác nhận `IAvailabilityBroadcaster` đăng ký Singleton đúng, viết test kiểm tra không bị nhầm lifetime Scoped

---

## 10. Test bắt buộc

- Mở 2 tab trình duyệt cùng xem 1 show, 1 tab giữ ghế → tab kia phải nhận update trong SSE mà không cần reload
- Ngắt kết nối `InventoryNotifyListener` giữa chừng (kill network tới Postgres tạm thời) → xác nhận reconnect tự động sau 5s, không crash instance
- Test load nginx thật (không chỉ Kestrel dev) → xác nhận data đến ngay lập tức, không bị buffer trễ
- Test giao dịch giữ 100 ghế cùng lúc → xác nhận toàn bộ 100 thay đổi đến được FE (qua chunk NOTIFY), không mất ghế nào
- Test nhiều instance API (chạy 2 instance cùng lúc, load balancer round-robin) → client subscribe vào instance A, giao dịch xảy ra xử lý ở instance B → xác nhận client vẫn nhận được update (kiểm chứng đúng cơ chế LISTEN/NOTIFY hoạt động xuyên instance)
