# 🏛️ SYSTEM ARCHITECTURE & TECHNICAL SPECIFICATIONS (TSS)
**Dự án:** Hệ thống Đặt vé Sự kiện & Check-in Thông minh (High-Performance Event Ticketing Platform)  
**Phiên bản:** v1.0.0  
**Tác giả:** System Architecture Team  
**Cập nhật lần cuối:** 2026-08-13  

> **Trạng thái:** Exploratory technical designs. Các thành phần Redis, MQ, SSE, edge waiting room và offline check-in là giả thuyết cần ADR, threat model và benchmark trước production. Khi có xung đột, [`booking-consistency.md`](booking-consistency.md), security documents và ADR mới hơn được ưu tiên.

> **Frontend rendering:** Áp dụng kiến trúc SPA-first theo [`rendering-strategy.md`](rendering-strategy.md). Map Editor, seat map, checkout và các portal chạy trong SPA; SSR chỉ giữ cho authentication flow khi cần. SEO public routes được xử lý bằng metadata, static generation/prerender hoặc ADR ngoại lệ nếu có số liệu chứng minh nhu cầu.

---

## 📑 MỤC LỤC TỔNG QUAN

- [TSS-01: Visual Map & Seating Chart Engine (Konva.js & SVG)](#-tss-01-visual-map--seating-chart-engine)
- [TSS-02: High-Concurrency Seat Locking & ACID Strategy (Redis & Message Queue)](#-tss-02-high-concurrency-seat-locking--acid-strategy)
- [TSS-03: Real-Time Event Synchronization Architecture (SSE & HTTP/2)](#-tss-03-real-time-event-synchronization-architecture)
- [TSS-04: Dynamic TOTP QR Code & Offline Check-in Engine (HMAC & Edge Sync)](#-tss-04-dynamic-totp-qr-code--offline-check-in-engine)
- [TSS-05: High-Traffic Surge Protection & Waiting Room (Virtual Queue & Anti-Bot)](#-tss-05-high-traffic-surge-protection--waiting-room)

---

## 📄 TSS-01: Visual Map & Seating Chart Engine

* **Mã tài liệu:** `TSS-01-MAP`
* **Phân vùng:** Frontend Engine / Canvas Renderer
* **Mục tiêu:** Thiết kế công cụ khởi tạo sơ đồ bản đồ (Map Builder) và Renderer tương tác phía Frontend với hiệu năng render đạt 60 FPS.

### 1. Data Schema Specs
Cấu trúc lưu trữ JSON phân cấp (**Domain Data Standards**):

```json
{
  "eventId": "EVT-2026-X",
  "canvasConfig": { 
    "width": 1200, 
    "height": 800 
  },
  "bgImageUrl": "[https://cdn.platform.com/uploads/venue-map.jpg](https://cdn.platform.com/uploads/venue-map.jpg)",
  "zones": [
    {
      "zoneId": "ZONE-VIP-A",
      "zoneName": "Khu VIP A",
      "pricing": 2000000,
      "type": "RESERVED",
      "points": [100.5, 120.0, 300.0, 120.0, 280.0, 250.0, 80.0, 250.0],
      "seats": [
        { "seatId": "A1-01", "row": "A1", "col": 1, "x": 120, "y": 140 },
        { "seatId": "A1-02", "row": "A1", "col": 2, "x": 150, "y": 140 }
      ]
    }
  ]
}

```

### 2. Rendering & Interaction Strategy

* **Admin Map Builder:**
* Dùng `Konva.js` dựng Canvas. Bật chế độ vẽ `closed: true` cho `Konva.Line` tạo Polygon.
* Quản lý việc kéo thả các đĩa điều khiển (`Konva.Circle` Anchor Points) để thay đổi tọa độ đỉnh của Polygon theo thời gian thực.


* **Client Map Viewer (Tối ưu Layering & LOD):**
* Tải JSON sơ đồ qua CDN Edge.
* Render phân tầng bằng `Konva.Layer`:
* `Layer 1`: Static Background (Ảnh mặt bằng/Sơ đồ khung).
* `Layer 2`: Interactive Polygon Zones (Dành cho việc chọn khu vực ở Zoom Level 1).
* `Layer 3`: Seat Nodes (Bật/tắt theo mức độ Zoom / LOD - Level of Detail).


* **LOD Optimization Rule:** Chỉ render toàn bộ ghế chi tiết (Individual Seat Nodes) khi người dùng Zoom Canvas vào mức `scale >= 1.5x` để tối ưu bộ nhớ DOM/Canvas memory.



---

## 📄 TSS-02: High-Concurrency Seat Locking & ACID Strategy

* **Mã tài liệu:** `TSS-02-LOCK`
* **Phân vùng:** Backend Core Engine / Database Architecture
* **Mục tiêu:** Giải quyết triệt để bài toán tranh chấp (Overbooking) và đảm bảo tính nguyên tử (ACID) ở quy mô hàng ngục ngàn Request/giây.

### 1. Distributed Lock Protocol (Redis Lua Script)

Phương án thăm dò dưới đây cho thao tác giữ chỗ đi qua Redis Lua Script. Đây **không còn là quyết định mặc định của MVP**; thiết kế baseline hiện dùng relational database làm source of truth theo [`booking-consistency.md`](booking-consistency.md).

```lua
-- KEYS[1]: seat:zone_A:A1_01
-- ARGV[1]: userId
-- ARGV[2]: ttl (900 seconds = 15 mins)

local current_status = redis.call('GET', KEYS[1])

if not current_status then
    -- Ghế trống -> Tiến hành Lock
    redis.call('SET', KEYS[1], ARGV[1], 'EX', ARGV[2])
    return 1 -- Lock Thành Công
else
    return 0 -- Ghế Đã Bị Khóa bởi người khác
end

```

### 2. Transaction Flow & Persistence Matrix

```
[Client Request] 
      │
      ▼
┌──────────────┐      Success      ┌─────────────────────────┐
│ Redis Lock   │ ────────────────► │ Push Event to MQ        │
└──────────────┘                   │ (Kafka / RabbitMQ)      │
      │ Failure                    └─────────────────────────┘
      ▼                                         │
[Reject 409]                                    ▼
                                   ┌─────────────────────────┐
                                   │ DB Worker (SQL Tx)      │
                                   └─────────────────────────┘

```

* **Pessimistic Buffer:** Khóa ghế bằng Redis Key TTL (15 phút).
* **Async DB Write (Message Queue):** Khi Redis Lock thành công $\rightarrow$ Bắn `SeatLockedEvent` vào Kafka / RabbitMQ.
* **Database ACID Boundary:** Worker rút Event từ Queue $\rightarrow$ Thực thi SQL Transaction với Isolation Level `READ COMMITTED` hoặc `REPEATABLE READ`:

```sql
BEGIN TRANSACTION;
  -- Cập nhật trạng thái ghế
  UPDATE Seats 
  SET status = 'LOCKED', 
      locked_until = NOW() + INTERVAL '15 minutes' 
  WHERE seat_id = 'A1-01' AND status = 'AVAILABLE';
  
  -- Tạo đơn hàng tạm thời
  INSERT INTO Orders (order_id, user_id, seat_id, status, expire_at) 
  VALUES ('ORD-1234', 'USR-88', 'A1-01', 'UNPAID', NOW() + INTERVAL '15 minutes');
COMMIT;

```

### 3. Timeout Cleanup Engine

Dùng **Delay Message Exchange** (đặt độ trễ 15 phút) $\rightarrow$ Sau 15 phút, Worker kiểm tra trạng thái đơn hàng:

* Nếu đơn hàng vẫn ở trạng thái `UNPAID` $\rightarrow$ Thực thi:
1. `UPDATE Seats SET status = 'AVAILABLE'` trong DB.
2. Xóa Key tương ứng trên Redis (`DEL seat:zone_A:A1_01`).
3. Bắn event Broadcast nhả ghế qua hệ thống SSE.



---

## 📄 TSS-03: Real-Time Event Synchronization Architecture

* **Mã tài liệu:** `TSS-03-SYNC`
* **Phân vùng:** Realtime Communications / Gateway
* **Mục tiêu:** Đẩy dữ liệu trạng thái sơ đồ ghế (Available / Locked / Sold) theo thời gian thực tới toàn bộ Client qua **SSE (Server-Sent Events)**.

### 1. Topology & Protocol Selection

* **Protocol:** Server-Sent Events (SSE) qua HTTP/2. *(Lý do chọn SSE thay cho WebSocket: Tối ưu băng thông cho luồng dữ liệu 1 chiều Server $\rightarrow$ Client, hỗ trợ Auto-reconnect native vàMultiplexing qua HTTP/2).*
* **Message Broker Integration:** Redis Pub/Sub Engine.

```
┌─────────────────┐     Pub     ┌──────────────────┐
│ API Lock Engine │ ──────────► │ Redis Pub/Sub    │
└─────────────────┘             └──────────────────┘
                                          │ Sub
                                          ▼
┌─────────────────┐   HTTP/2    ┌──────────────────┐
│ Client UI App   │ ◄────────── │ SSE Gateway Node │
└─────────────────┘   Stream    └──────────────────┘

```

### 2. SSE Server Endpoint (ASP.NET Core Implementation)

```csharp
[HttpGet("zones/{zoneId}/stream")]
public async Task GetZoneStream(string zoneId, CancellationToken cancellationToken)
{
    Response.Headers.Add("Content-Type", "text/event-stream");
    Response.Headers.Add("Cache-Control", "no-cache");
    Response.Headers.Add("X-Accel-Buffering", "no"); // Tắt buffering nếu dùng Nginx Reverse Proxy

    var subscriber = _redis.GetSubscriber();
    await subscriber.SubscribeAsync($"zone:{zoneId}:events", async (channel, message) =>
    {
        // Event Batching: Gom gói tin dạng JSON
        await Response.WriteAsync($"data: {message}\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    });

    while (!cancellationToken.IsCancellationRequested) 
    { 
        await Task.Delay(1000, cancellationToken); 
    }
}

```

### 3. Client Resilience Policy

* **Adaptive Short Polling (Fallback):** Nếu kết nối SSE rớt quá 3 lần liên tiếp $\rightarrow$ Frontend tự động hạ cấp xuống chế độ Short Polling `GET /zones/{id}/status` định kỳ **5s/lần** (Response được cache tại CDN Edge).
* **Exponential Backoff with Jitter:** Thuật toán Reconnect cho kết nối SSE:
$$\text{Delay} = \min\left(\text{Cap}, \text{Base} \times 2^{\text{attempt}}\right) + \text{Random\_Jitter}$$



---

## 📄 TSS-04: Dynamic TOTP QR Code & Offline Check-in Engine

* **Mã tài liệu:** `TSS-04-CHECKIN`
* **Phân vùng:** Edge Security / Local Verification Engine
* **Mục tiêu:** Chống chụp ảnh màn hình bán lại (Anti-screenshot), thực hiện xác thực vé tại cổng **hoàn toàn Offline (Latency < 300ms)**.

### 1. Dynamic QR Code Payload Standard

Mã QR chứa một chuỗi payload mã hóa rút gọn với thuật toán HMAC:

$$\text{Payload} = \text{Ticket\_ID} \mid \text{Time\_Step} \mid \text{HMAC-SHA256}(\text{Secret\_Key}, \text{Ticket\_ID} : \text{Time\_Step})[0..10]$$

* **Time Step ($T$):** $T = \lfloor \text{Unix\_Timestamp} / 15 \rfloor$ (Mã QR xoay vòng, tự làm mới sau mỗi 15 giây).
* **Secret Key:** Chuỗi mã hóa 256-bit tạo riêng cho từng vé ngay khi giao dịch thành công.

### 2. Offline Verification Algorithm (Scanner Architecture)

* **Pre-event Sync Phase:** Tải toàn bộ danh sách `Ticket_ID` + `Secret_Key` của sự kiện về Database **SQLite** cục bộ trên thiết bị quét trước giờ G.
* **Verification Rules (Latency Target < 1ms CPU time):**

```
 [QR Payload]
      │
      ▼
 1. Parse Payload ──────► [Invalid Format?] ──────► [REJECT]
      │
      ▼
 2. Lookup Local DB ────► [Not Found / Checked-in?] ─► [REJECT]
      │
      ▼
 3. Check Time Drift ───► [|T_server - T_client| > 1] ─► [REJECT (Expired)]
      │
      ▼
 4. Verify HMAC ────────► [Signature Mismatch?] ──► [REJECT (Forged)]
      │
      ▼
 5. [ACCEPT & UPDATE LOCAL DB]

```

### 3. Multi-Scanner Sync Protocol (Mesh / Local LAN)

Nhằm tránh tình trạng 1 vé quẹt ở Cổng A rồi chạy sang Cổng B quẹt tiếp khi không có Internet toàn cục, các máy quét chung mạng Wi-Fi LAN sẽ đồng bộ trạng thái qua gói tin UDP Broadcast siêu nhẹ:

```json
{
  "event": "CHECKIN_SYNC",
  "ticketId": "TICKET-8888",
  "timestamp": 1723456789,
  "deviceId": "SCANNER-GATE-01"
}

```

---

## 📄 TSS-05: High-Traffic Surge Protection & Waiting Room

* **Mã tài liệu:** `TSS-05-SURGE`
* **Phân vùng:** Traffic Control / WAF & Anti-Bot Infrastructure
* **Mục tiêu:** Bảo vệ hạ tầng khỏi các đợt bùng nổ lượng truy cập (Flash Sale) và triệt hạ Bot/Cày vé tự động.

### 1. Virtual Waiting Room Architecture (Phòng chờ ảo)

* **Edge Enforcement:** Toàn bộ truy cập vào đường dẫn `/booking/*` bị chặn lại tại tầng Cloudflare / Edge Proxy.
* **Queue Token Generation:**
* Người dùng được phân chia vào hàng đợi và nhận 1 JWT Token có thời hạn:
```json
{
  "pos": 15420,
  "passTime": 1723456000,
  "signature": "e3b0c44298fc1c149afbf4c8996fb924"
}

```


* Thuật toán **Token Bucket** xả từng đợt lượt vào (Cấu hình chuẩn: 1,000 token/phút vào Core App Engine).
* API Gateway tự động từ chối (`403 Forbidden`) mọi Request vào API chọn ghế nếu không kèm `PassToken` hợp lệ đã qua phòng chờ.



### 2. Bot Mitigation & Anti-Scalping Rules

* **TLS Fingerprinting (JA3/JA4):** Phân tích dấu vết TLS handshake để phát hiện và chặn đứng các Request xuất phát từ Headless Browsers (Puppeteer, Selenium, Python Requests) ngay tại WAF Edge.
* **Smart CAPTCHA Injection:** Kích hoạt Cloudflare Turnstile / reCAPTCHA v3 tốn ít thời gian người dùng **chỉ tại bước Submit giữ ghế** nếu điểm rủi ro (Risk Score) của Session $\ge 0.7$.
* **Rate Limiting Policy:** Khóa IP/Account nếu tần suất Request vượt quá **5 Requests/giây** trên nhóm API `/api/seats/lock`.

---

## 📌 BẢNG TRUY CẤP NHANH TÀI LIỆU CHO CÁC PHÂN VAI

| Vai trò (Role) | Tài liệu kỹ thuật cần đọc | Trọng tâm công việc |
| --- | --- | --- |
| **Backend Engineer** | `TSS-02`, `TSS-03`, `TSS-04` | Cấu hình Redis Lock, SQL Isolation Level, SSE Streams & HMAC Algorithms |
| **Frontend Engineer** | `TSS-01`, `TSS-03`, `TSS-04` | Tối ưu Canvas Konva.js, tích hợp SSE Stream Event & Render Dynamic QR |
| **DevOps / Infra** | `TSS-03`, `TSS-05` | Cấu hình Nginx HTTP/2 Unbuffered, Cloudflare WAF & Virtual Queue |
| **QA / Tester** | All (`TSS-01` $\rightarrow$ `TSS-05`) | Xây dựng Kịch bản Stress Test, Chaos Engineering & Kiểm thử Bảo mật |

> **Archived 2026-09-06 — superseded.** Thiết kế mục tiêu cũ đã được đối chiếu và thay thế bằng tài liệu production có truy vết theo chức năng. Nguồn tin cậy hiện tại: [bộ tài liệu production](F:/Learn/ticketing-platform/docs/00-tong-quan/kien-truc-tong-the.md). Giữ lại để truy vết lịch sử; không dùng làm đặc tả triển khai mới.
>
