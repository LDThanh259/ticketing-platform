# BACKEND — Buyer snapshot, rate limit Public Booking API, kiểm chứng counter GA

Ngày: 2026-09-26
Branch: `backend-booking-buyer-ratelimit-ga` (tách từ `backend-booking-public-api`, commit `5e17144`)
Phạm vi: backend + migration + test + tài liệu. **Không đụng frontend, không gọi/thay đổi
payment gateway, không tự chạy migration trên môi trường dùng chung hoặc đích.**

---

## 0. Tóm tắt

| Việc | Kết quả | Thay đổi code |
|---|---|---|
| 1. Buyer snapshot + consent | Xong | `Order.cs`, `BookingDbContext.cs`, `CreateOrderHandler.cs`, migration mới |
| 2. Rate limit 6 route | Xong | `BookingRateLimiter.cs` (mới), `BookingPublicEndpoints.cs`, `Program.cs`, `appsettings.json` |
| 3. GA `Held → Sold` | **Không có bug** — tài liệu sai | chỉ sửa tài liệu, **không sửa code** |

Điểm quan trọng nhất của task này nằm ở việc **không sửa code ở mục 3**: mô tả lỗi trong tài
liệu đã lỗi thời, và bằng chứng thu được không ủng hộ nó.

---

## 1. Buyer snapshot và bằng chứng chấp thuận điều khoản

### Trước khi sửa

`CreateOrderHandler` **đã** validate `buyer`, `termsAccepted`, `termsVersion` rồi **bỏ qua** —
không ghi ở đâu cả. Bảng `orders` không có cột nào cho buyer hay consent. Nghĩa là khi khách
hàng chấp nhận điều khoản, hệ thống không lưu lại bất kỳ bằng chứng nào; và khi có khiếu nại
thì không có dữ liệu để đối chiếu.

### Schema đã chọn

6 cột trên `orders`, **đều nullable**:

```
BuyerFullName  varchar(200)   BuyerEmail  varchar(254)   BuyerPhone varchar(20)
TermsAccepted  boolean        TermsVersion varchar(64)   TermsAcceptedAt timestamptz
```

Kèm `CHECK chk_order_buyer_consent` chỉ cho hai trạng thái:

- cả 6 cột `NULL` → dòng lịch sử, nghĩa là **"hệ thống chưa ghi nhận"**;
- đủ cả buyer + consent và `TermsAccepted = TRUE` → dòng mới.

Cấm trạng thái nửa vời (có buyer nhưng thiếu consent) và cấm `FALSE`.

Vế consent dùng `"TermsAccepted" IS TRUE` chứ không phải `= TRUE`. PostgreSQL coi CHECK là thỏa
khi kết quả **không phải FALSE**, mà NULL thì không phải FALSE — nên với `= TRUE`, một dòng đủ
buyer + version + timestamp nhưng consent NULL cho biểu thức NULL và **lọt qua** ràng buộc,
tức consent chưa xác nhận vẫn ghi được nếu có đường ghi khác ngoài handler. Đã kiểm chứng
bằng test: với `= TRUE` dòng đó **không bị chặn** (không ném exception), với `IS TRUE` thì bị
từ chối. Migration chưa áp dụng ở đâu nên sửa tại chỗ thay vì thêm migration thứ hai.

### Quyết định về nullability và dữ liệu cũ — và vì sao

Cột nullable là lựa chọn có chủ đích, không phải lười:

- **Dữ liệu cũ KHÔNG CÓ buyer/consent.** Không thể bịa giá trị cho hàng nghìn dòng lịch sử.
  `NULL` = "chưa ghi nhận" là nghĩa **đúng**; `''` hoặc `false` sẽ là nghĩa **sai**, và khi đọc
  lại sẽ kết luận nhầm rằng khách từ chối điều khoản.
- Nếu đặt `NOT NULL` + default, migration sẽ rewrite bảng và tạo dữ liệu giả.
- Toàn bộ ràng buộc "order mới luôn đủ" được đảm bảo bằng **hai lớp**: `ValidateBuyer()` chặn
  trước khi ghi trong handler, và CHECK constraint ở DB chặn lần nữa nếu có đường ghi khác.

### Luồng ghi

`CreateOrderHandler.HandleAsync`, ngay sau khi `ValidateBuyer()` đã pass:

```csharp
BuyerFullName = command.Buyer.FullName,
BuyerEmail    = command.Buyer.Email,
BuyerPhone    = command.Buyer.Phone,
TermsAccepted = true,
TermsVersion  = command.Buyer.TermsVersion,
TermsAcceptedAt = dbNow,          // NOW() của DB, KHÔNG phải DateTime.UtcNow
```

Cùng transaction với order + order items + bản ghi idempotency (`uow.CommitAsync` cuối cùng).
Dùng `dbNow` nên `TermsAcceptedAt == CreatedAt` — không lệch nhau, không phụ thuộc clock tiến
trình.

### Replay

Fingerprint idempotency (`ComputeOrderFingerprint`) đã gồm `buyer.*` và `buyer.TermsVersion`:

- replay **cùng** key + **cùng** payload → trả lại order gốc, snapshot giữ nguyên;
- replay cùng key + payload khác → 409 `IDEMPOTENCY_KEY_REUSED`, không ghi đè.

Đã kiểm bằng test, không chỉ bằng đọc code.

### PII không rò ra

Cả 6 trường **không** xuất hiện trong `OrderView`, GET order/list, hold response, error
detail, hay log. Test `BookingBuyerConsentTests` quét thẳng chuỗi response của create / get /
list / hold / cả lỗi validation, và khẳng định body không chứa tên/email/điện thoại/version
điều khoản/thời điểm chấp thuận (kể cả tên trường). Owner scope và 404 không tiết lộ giữ nguyên.
Task này **cố ý không mở** endpoint nào đọc PII.

### Migration

`20260926173810_AddOrderBuyerConsent` — 6 `ADD COLUMN` nullable + `ADD CONSTRAINT`.

- Không `NOT NULL` → không rewrite bảng, không cần downtime dài.
- Chỉ `ADD CONSTRAINT` validate ngay; vì cột mới đều `NULL` nên constraint đúng với mọi dòng
  cũ, không quét lâu.
- **Cách áp dụng có kiểm soát:** migration chạy được trực tiếp trên DB đang phục vụ, không
  cần bảng tạm. Thứ tự đề xuất cho môi trường đích:
  1. deploy phiên bản cũ (chưa dùng cột mới) — an toàn, không đổi hành vi;
  2. `dotnet ef database update` (hoặc bước release tương đương) để áp migration;
  3. deploy phiên bản mới bắt đầu ghi buyer/consent.
  Bước 1 và 2 có thể đảo thứ tự vì cột nullable, nhưng giữ đúng thứ tự trên thì không bao giờ
  có downtime.
- **Chưa áp dụng ở bất kỳ môi trường dùng chung/đích nào** — việc đó thuộc quy trình release.
- `Down` xoá 6 cột → **dữ liệu buyer đã ghi sẽ mất, không khôi phục được**.

### Lưu giữ / xoá PII — gate chưa đóng

Repo **không** định nghĩa chính sách thời hạn lưu PII, quyền truy cập nội bộ, hay nghĩa vụ
xoá theo pháp luật cho dữ liệu mua hàng. Vì vậy báo cáo này **không tuyên bố đã tuân thủ**:
đã ghi đúng dữ liệu và bằng chứng chấp thuận, còn thời hạn lưu / quyền đọc / nghĩa vụ xoá vẫn
cần quyết định của chủ repo và tư vấn pháp lý. Đây là gate mở, xem mục 4.

---

## 2. Rate limit public Booking API

### Policy và cấu hình

Cấu hình `Booking:RateLimit` trong `appsettings.json`, đọc ở
`BookingRateLimiterSetup.AddBookingRateLimitPolicies` — **không có số hard-code trong endpoint**.

| Khóa | Mặc định | Override |
|---|---|---|
| `WritePermitPerActor` | 20 | `Booking__RateLimit__WritePermitPerActor` |
| `WritePermitPerIp` | 120 | `Booking__RateLimit__WritePermitPerIp` |
| `ReadPermitPerActor` | 120 | `Booking__RateLimit__ReadPermitPerActor` |
| `ReadPermitPerIp` | 600 | `Booking__RateLimit__ReadPermitPerIp` |
| `Window` | `00:01:00` | `Booking__RateLimit__Window` |

Lý do chọn: người mua thật không tạo hơn vài hold/order mỗi phút, nên 20/phút chặn script spam
mà vẫn để bấm lại bình thường. Ngưỡng IP phải rộng hơn ngưỡng actor vì một IP có thể phục vụ
nhiều tài khoản (quán vé, máy POS, NAT).

### Hai ngân sách, cùng áp

Mỗi request bị trấn **một ngân sách theo actor** và **một ngân sách theo IP**, và phải vượt cả
hai. Hệ quả cần nói rõ:

- tài khoản đổi IP **không** lách được ngưỡng actor (ngân sách actor gắn với tài khoản);
- một IP gánh nhiều tài khoản **vẫn** bị chặn ở ngưỡng IP.

`RequireRateLimiting` của ASP.NET Core chỉ nhận **một** tên policy, và trên .NET 9
`PartitionedRateLimiter<T>` không còn là `RateLimiter` nên không dùng được
`CreateChained` từ `RateLimitPartition`. Vì vậy `TwoBudgetLimiter` là một `RateLimiter` nhỏ tự
viết gộp hai ngân sách. Bộ đếm nằm trong `BudgetRegistry` **chia sẻ theo key** (actor / IP)
qua `MemoryCache` có sliding expiration — nếu mỗi partition có bộ đếm riêng thì đổi tài khoản
trên cùng IP sẽ reset ngưỡng IP và làm mất hết ý nghĩa.

**Khoá bộ đếm phải chứa cả policy.** Bộ đếm được tạo ở lần truy cập *đầu tiên*. Nếu khoá chỉ
gồm `actor`/`ip` thì **thứ tự request quyết định ngưỡng**: một GET đến trước tạo bộ đếm mang
ngưỡng đọc (120/phút) và các POST sau đó âm thầm được 120 thay vì 20; chiều ngược lại thì GET
bị giới hạn 20. Khoá thật là `{policy}|a:{actor}` và `{policy}|i:{ip}`, có test theo cả hai
thứ tự.

**Vòng đời partition.** `PartitionedRateLimiter` của ASP.NET Core giữ một `Dictionary` các
partition và chỉ dọn khi `RateLimiter.IdleDuration` hết hạn — trả `null` nghĩa là **không bao
giờ** được dọn. Khoá partition ghép `actor + ip` nên cardinality có thể rất cao (đổi IP liên
tục), nên `TwoBudgetLimiter` báo idle theo **số lease đang giữ**: còn lease thì `null`, hết
lease thì hết hạn sau một window không hoạt động. Không hỏi lại limiter con vì
`FixedWindowRateLimiter.IdleDuration` trả `null` sau khi từng cấp permit — không dùng làm tín
hiệu được. Bộ đếm thật nằm ở `BudgetRegistry` nên dọn partition chỉ hủy object bọc, **không
làm mất số đếm**.

**Bộ đếm phải tạo nguyên tử — đã đo, không phải suy đoán.** `MemoryCache.GetOrCreate` KHÔNG
atomic: probe 16 luồng đồng thời cùng một key cho thấy factory chạy **16 lần**. Hệ quả có thật
trong hệ thống: 12 request đồng thời cùng IP tạo 12 partition, vài partition nhận bộ đếm IP
riêng nên **9-11 request lọt** thay vì 8 (đo được 3/8 lần chạy vượt ngưỡng). Thay bằng
`ConcurrentDictionary.GetOrAdd`: factory vẫn có thể chạy nhiều lần nhưng mọi luồng đều nhận
**cùng một** instance, instance thua bị `Dispose` ngay. Sau khi sửa, 6/6 lần chạy cho đúng 8.

**Loại entry không được dispose.** Nếu kho tự quét rồi `Dispose` limiter, một entry vừa bị loại
vẫn có thể đang được một partition đã tạo từ trước dùng → `ObjectDisposedException` → 500. Nhánh
trần cứng nguy hiểm hơn: loại theo thứ tự rảnh nhất **không kiểm tra lại** sau khi gỡ, nên loại
được cả bộ đếm đang chạy.

Cách tránh: **không còn gì để dispose**. `FixedWindowRateLimiter` với `AutoReplenishment = true`
tạo timer nạp permit và timer giữ limiter sống mãi — chính vì thế mới sinh ra nhu cầu dispose,
và dispose lại mở ra race với request đang chạy. Bộ đếm fixed-window tự viết
(`FixedWindowBudget`) không có timer: sang window mới thì tự đầy lại khi có request chạm tới.
Không timer ⇒ không rò tài nguyên, và loại entry chỉ là bỏ tham chiếu nên **luôn** an toàn với
request đang chạy — race biến mất theo kiểu dữ liệu chứ không phải bằng điều phối phức tạp.

Kèm theo đó, `TwoBudgetLimiter` giờ **tra cứu lại bộ đếm ở mỗi lần acquire** thay vì giữ tham
chiếu cố định từ lúc tạo partition. Nếu giữ tham chiếu cũ, sau khi kho gỡ entry thì partition
đó dùng một bộ đếm tách rời với các partition mới của cùng actor/IP — ngân sách bị chia đôi.

**Chỉ loại bộ đếm đã hết hạn, kể cả khi chạm trần.** Nhánh trần cứng trước đây loại entry ít
được chạm nhất **không đòi hỏi entry đã hết hạn**. Loại một bộ đếm còn sống nghĩa là request kế
tiếp tạo bộ đếm mới với quota mới — tức **đúng lúc tải cao và kho đông nhất thì giới hạn lại
bị nới**. Đánh đổi đó tệ hơn nhiều so với việc kho phình thêm một chút, nên `MaxTrackedBudgets`
giờ là trần **mềm**: nó chỉ quyết định quét bao lâu một lần (vượt trần thì quét nhanh gấp 10
lần), không quyết định loại entry nào. Ràng buộc bộ nhớ thực tế vẫn có: số entry tăng theo tốc
độ key mới × 2 window, mỗi entry chỉ vài chục byte. Đánh đổi này được nêu thẳng thay vì giấu:
nếu cần trần cứng thật sự thì phải chấp nhận nới giới hạn, hoặc chuyển sang store dùng chung.

**Tra cứu bằng vòng lặp, không dùng indexer.** Sau khi `TryAdd` thất bại vì một luồng khác vừa
thêm cùng key, key đó có thể biến mất trước khi ta đọc lại (sweep của luồng đó gỡ nó) —
`_entries[key]` sẽ ném `KeyNotFoundException` và biến một request thành 500. Nay `Get` lặp lại
tra cứu: trạng thái luôn được đọc lại từ dictionary, không giả định key còn tồn tại.

**Chỉ một sweep chạy tại một thời điểm, và gỡ đúng entry đã kiểm tra.** Throttle kiểu
check-rồi-ghi mốc (`if (now < _nextSweepAt) return;` rồi mới `Exchange`) **không** phải mutex —
hai luồng đều có thể đọc mốc cũ, cùng vượt qua, rồi cùng quét. Với hai sweep song song, cả hai
có thể đã thấy cùng một entry hết hạn; sweep thứ hai gỡ nhầm entry **mới** vừa được tạo thay
thế tại cùng key rồi thêm lại entry cũ — lần thêm lại thất bại vì key đã có người mới. Kết quả
là **hai ngân sách cùng sống cho một key** và quota bị chia đôi, tức limiter cho qua quá ngưỡng.

Đã sửa cả ba tầng:
1. `Interlocked.CompareExchange` làm mutex quanh **toàn bộ** thân sweep, không chỉ lúc lấy mốc.
2. Gỡ bằng `ICollection<KeyValuePair<…>>.Remove(pair)` — so khớp **cả key và value**, nên
   không bao giờ gỡ nhầm entry khác vừa được tạo tại cùng key.
3. `Entry` có trạng thái *retired*: bước kiểm tra hết hạn nằm trong **cùng khoá** với `Touch`
   nên không thể gỡ một entry vừa được chạm; `TryTouch` trả false cho entry đã retired nên
   `Get` bỏ qua nó thay vì giữ một bộ đếm đang bị gỡ. Nếu gỡ hỏng thì `Unretire()` để entry
   không mắc kẹt ở trạng thái không ai chạm được (sẽ khiến `Get` quay vòng vô tận).

Test chặn: `RegistryEviction_UnderLoad_NeverProducesA500` — 40 request đồng thời với
`MaxTrackedBudgets = 1` để kho **luôn** ở trạng thái vượt trần và mọi lần miss đều phải quét; mọi
response phải là 2xx/401/429, tuyệt đối không 500. Test này chặn được cả lỗi dispose khi loại
entry lẫn lỗi `KeyNotFoundException` khi tra cứu.

**Rate limiter chạy TRƯỚC authorization.** `RequireAuthorization()` nằm trên group booking, nên
với `UseRateLimiter()` đứng sau `UseAuthorization()`, request không có session bị 401 trước khi
policy chạy — tức **không request ẩn danh nào bị tính quota IP**. Đã đo: 10/10 request ẩn danh
trả 401, không request nào bị chặn. Đã chuyển `UseRateLimiter()` lên trước `UseAuthorization()`.
Đánh đổi có chủ đích và đã ghi trong `Program.cs`: request ẩn danh hết quota nhận **429 thay
vì 401**. `SessionAuthenticationMiddleware` chạy trước nên partition key theo actor vẫn lấy
được từ claims; request ẩn danh rơi về `actor:anon:{ip}` nên chỉ còn một chiều IP. Với cấu hình
test, actor-ẩn-danh dùng chung ngân sách với IP và chặt hơn (3 < 8), nên 3 request 401 rồi 7
request 429 — test ghim đúng số đếm này.

**Không hoàn permit.** Đã kiểm chứng trực tiếp: `FixedWindowRateLimiter` không trả permit khi
lease bị dispose (acquire hết quota rồi dispose, lần acquire sau vẫn bị từ chối). Nên một
request bị IP từ chối vẫn tiêu hao một permit của actor, và API `RateLimiter` không có cách
"xem trước rồi mới trừ" (`RateLimiterStatistics` là số liệu thống kê, đọc rồi hành động vẫn là
race). Hệ quả là giới hạn **chặt hơn**, không lỏng hơn — không tạo đường lách. Hành vi này
được ghim bằng test để đổi thứ tự acquire về sau không lặng lẽ phá vỡ.

### 429 đúng convention của repo

`OnRejected` bị ghi đè vì mặc định của ASP.NET Core là text thuần. Body là Problem Details
chuẩn (`code` **số** 1429 `BusinessErrorCodes.RateLimited`, `type`, `title`, `correlationId`)
và `Retry-After` lấy từ lease thật của fixed window. `QueueLimit = 0` → vượt ngưỡng là 429
ngay, **không xếp hàng**.

Không rò tài nguyên: limiter chạy trước handler, và body 429 **giống hệt nhau** dù vượt
ngưỡng actor hay IP, nên không phân biệt được "tài nguyên có tồn tại" — test
`Limit_DoesNotRevealWhetherResourceExists` khoá lại điều này.

### Forwarded headers — lỗ hổng đã đóng, kèm lỗi tự phát hiện

`ForwardedHeadersOptions` mặc định *tin mọi proxy*: `KnownProxies`/`KnownNetworks` rỗng nghĩa
là trust anything. Nếu để nguyên, client tự gửi `X-Forwarded-For` sẽ đổi được
`RemoteIpAddress` và **lách được mọi giới hạn theo IP**. Nay `X-Forwarded-For` chỉ được xử lý
khi có **ít nhất một** proxy/CIDR **parse hợp lệ** trong `ReverseProxy:KnownProxies` /
`KnownNetworks`. `X-Forwarded-Proto` giữ nguyên như cũ để không phá scheme/redirect sau TLS
termination.

> **Lỗi do chính bản sửa đầu tiên gây ra, phát hiện bởi test.** Phiên bản đầu quyết định
> "có tin XFF không" bằng **độ dài mảng cấu hình** thay vì số địa parse được. Hệ quả: đặt
> `ReverseProxy__KnownProxies__0=""` (mục rỗng, rất dễ xảy ra khi deploy) làm mảng khác rỗng
> → `KnownProxies` vẫn rỗng → **quay lại tin mọi proxy**, tức đúng lỗ hổng đang sửa. Test
> `ClientSpoofedXForwardedFor_DoesNotBypassIpQuota` bắt được đúng tình huống này (trả 200 thay
> vì 429). Đã sửa thành "ít nhất một mục parse hợp lệ" + log cảnh báo khi có mục hỏng.

`UseForwardedHeaders` phải chạy **trước** `UseRateLimiter` (partition key đọc
`RemoteIpAddress`) — đã kiểm và giữ nguyên thứ tự trong `Program.cs`.

### Ảnh hưởng tới limiter của Identity — đã xử lý

`IdentityRateLimitMiddleware` cũng partition theo IP và các test cũ mô phỏng nginx bằng
`X-Forwarded-For`. Với mặc định mới, các test đó sẽ hỏng. Đã khai báo test server (loopback)
là proxy tin cậy trong `TestSessionFactory.UseInMemoryIdentity` — đúng ngữ nghĩa: trong test,
"reverse proxy" chính là test server.

### Gate vận hành (cần người triển khai)

`production/docker-compose.yml` đặt nginx trước backend. Nếu **không** khai báo proxy, IP mọi
người dùng sẽ bị gộp thành địa chỉ IP của container nginx, và các ngưỡng theo IP sẽ
trở nên vô nghĩa. Cần đặt (qua biến môi trường):

```
ReverseProxy__KnownNetworks__0=<subnet của docker network trong compose>
```

hoặc `ReverseProxy__KnownProxies__0=<IP của container nginx>`. Khi thiếu, app ghi log
mức Information để không bị bỏ qua âm thầm.

---

## 3. GA `HeldQuantity → SoldQuantity` — không tái hiện được lỗi, nên không sửa

### Điều được yêu cầu kiểm và điều thực tế

`docs/module-inventory/02-ky-thuat.md` (mục "Lỗi và edge case") khẳng định: *"MarkSoldAsync chỉ
đánh bucket_hold Released và không chuyển HeldQuantity sang SoldQuantity; confirm GA vẫn trả
thành công."*

Đọc code hiện tại cho thấy khẳng định đó **không còn đúng**. `MarkSoldAsync` chạy CTE
`sold → agg → moved` trong **một** statement:

- `sold` đánh `Released = TRUE` trên các row `inventory_bucket_holds` của hold;
- `agg` gom `SUM("Quantity")` theo bucket;
- `moved` trừ `HeldQuantity`, cộng `SoldQuantity`, tăng `Version`, có guard
  `b."HeldQuantity" >= agg.qty`;
- hàm kiểm tra `bucketResults.Count != activeBucketQuantities.Count` để fail nếu thiếu bucket.

`GaHoldReleaseTests` cũng đã assert `(0, 2)` sau khi bán. Vậy cơ chế có đúng không?

### Cách kiểm: chạy đúng nhánh chưa từng được chạy

Hai điều khiến việc này dễ kết luận sai:

1. `MarkSoldAsync` rẽ nhánh theo `ownsTransaction = _db.Database.CurrentTransaction is null`.
   Test cũ gọi trực tiếp với context **chưa** enlist → nhánh `tx = null` (tự mở transaction).
   `PaymentSettlementService` enlist `inventoryDb` vào UoW (dòng 124) rồi mới gọi
   `MarkSoldAsync` → nhánh **khác**: không tự mở transaction, mọi CTE chạy trên transaction
   của UoW.
2. **Toàn bộ** test settlement của Payment dùng `StubInventoryReservation` — chỉ đếm "gọi
   MarkSold mấy lần", không hề chạy logic tồn kho thật. Nhánh enlistment vì thế **chưa từng**
   được chạy trên PostgreSQL thật.

Vì vậy đã viết `GaSettlementCounterTests` (6 case) chạy **đúng** nhánh enlistment, trên
PostgreSQL thật, có booking + inventory thật:

| Case | Khẳng định |
|---|---|
| `GaOnly_Settlement_MovesHeldToSold_ExactlyOnce` | `(held 3 → 0, sold 0 → 3)`, capacity giữ 100, còn lại 97, `Released = TRUE` |
| `MixedSeatAndGa_Settlement_MovesBoth` | cả bucket lẫn unit chuyển sang Sold; ghế khác không bị đụng |
| `RepeatedSettlement_SameHold_DoesNotDoubleCount` | settlement lần 2 phải **throw**, `sold` vẫn 4 — không nhân đôi |
| `ConcurrentSettlement_SameHold_CountsExactlyOnce` | hai settlement song song: đúng 1 thắng, `sold = 5` |
| `RollbackMidSettlement_LeavesCountersAndHoldUnchanged` | rollback giữa chừng: counter về `(6, 0)`, row chưa `Released`, order vẫn `PendingPayment`, hold vẫn `Active` |
| `ExpiredHold_IsNotSold_AndSweepStillSeesAllocation` | hold hết hạn không bán được, sweep sau đó hoàn trả **đúng một lần** |

### Kết luận

**Không tái hiện được lỗi. Không sửa code.** Cả 6 case pass ngay từ đầu, không cần sửa gì.
Invariant đang được giữ đúng. Việc sửa "theo mô tả" lúc này sẽ là sửa đúng thứ đang chạy tốt
và làm hỏng nó — nên dừng lại và ghi bằng chứng.

Đã sửa tài liệu: đường sai ở `docs/module-inventory/02-ky-thuat.md` được gạch ngang và thay
bằng mô tả đúng kèm con trỏ tới test.

### Phạm vi đã kiểm và giới hạn

- Đã kiểm: GA-only, seat+GA, retry lặp, đồng thời, rollback, hết hạn, và tương tác với sweep.
- **Chưa** kiểm: `late success / refund` (đường `LateSuccessRefundPending` của
  `PaymentSettlementService`) chạy qua đường settlement mà bỏ `MarkSoldAsync`, nên nó không
  đụng counter — nhưng chưa có test khẳng định điều đó ở cấp DB. Xem gate.
- **Chưa** kiểm thứ tự khoá giữa settlement và cancel/expiry dưới tải nặng; test đồng thời hiện
  chỉ chạy 2 luồng.

### Hợp đồng này thuộc về Payment, đã ghi lại trong docs Payment

Điểm vào duy nhất đổi trạng thái tiền là
`IPaymentSettlementService.ApplyVerifiedPaymentSuccessAsync`, và **chính nó** gọi
`inventory.MarkSoldAsync` — tức `HeldQuantity → SoldQuantity` nằm trong luồng Payment, không
phải Booking. Đã bổ sung `docs/module-payment/02-ky-thuat.md` mục
"Hợp đồng `Held → Sold` khi settlement": cửa vào duy nhất, thứ tự khoá, hai điều khoá bên trong
`MarkSoldAsync` (chuyển số bằng MỘT statement; `Released = true` chỉ là cờ chặn sweep trừ
nhầm, tuyệt đối không trừ thêm lần nữa — sai chỗ này là rò capacity vĩnh viễn), xử lý lỗi
rollback, và ranh giới PII.

**Không sửa code Payment.** Đã kiểm: 6 cột mới trên `orders` đều `nullable: true`; Payment chỉ
đọc `orders` chứ không ghi nên CHECK constraint mới không vướng; Payment gọi Booking **in-process**
qua `BookingDbContext` chứ không qua HTTP nên rate limiter của Booking không áp lên Payment;
các field Payment đọc (`Status`, `ExpiresAt`, `ActorId`) không đổi. Build sạch, 880 test pass
sau khi merge vào `develop`.

---

## 4. Test đã chạy

Đều trên PostgreSQL thật (`localhost:5433`) trừ khi ghi khác.

### Mới trong task này

| Lớp test | Số | Nội dung |
|---|---|---|
| `BookingBuyerConsentTests` | 15 | ghi snapshot + mốc DB; trim; 6 case thiếu/sai buyer hoặc consent → không ghi gì; replay cùng key không tạo order thứ hai và không ghi đè; create/get/list/hold/lỗi không chứa PII |
| `BookingBuyerConsentMigrationTests` | 3 | migration chạy trên schema có order cũ (dựng về `InitialBookingSchema`, chèn dữ liệu bằng SQL thô, migrate lên); CHECK chặn nửa vời, `TermsAccepted = FALSE`, và **`TermsAccepted = NULL`**. Dùng database riêng `ticketing_booking_migration_test` |
| `BookingRateLimitTests` | 18 | 429 + Problem Details + `Retry-After`; 429 không lộ sự tồn tại; partition actor và IP độc lập; đổi IP không reset quota actor; `X-Forwarded-For` giả mạo không lách được; auth 401 và owner scope không đổi; cả 6 route đều có policy; **read và write là hai ngân sách riêng** (cả hai thứ tự GET→POST và POST→GET); bị IP từ chối vẫn tiêu hao permit actor (hành vi được ghim); 25 cặp actor/IP khác nhau vẫn giới hạn đúng; **burst đồng thời: cùng actor từ nhiều IP** và **nhiều actor từ cùng một IP** — bắt đúng lỗi tạo bộ đếm không nguyên tử; **request ẩn danh bị tính quota** (trước fix: 10/10 request 401, không request nào bị chặn); **loại entry dưới tải đồng thời không sinh 500** (vượt trần kho liên tục); **sweep chạy song song không làm chia quota** (window 1s + trần 1 + burst đồng thời, mỗi key chỉ được đúng 1 lượt) |
| `GaSettlementCounterTests` | 6 | bảng ở mục 3 |

### Kết quả toàn backend

`Ticketing.sln` **chỉ chứa 3 project test**; `MapDefinition` và `Media` không nằm trong
solution nên phải chạy riêng. Đã chạy cả 5.

| Project | Cách chạy | Kết quả |
|---|---|---|
| Ticketing.Api.Tests | `dotnet test production/Ticketing.sln` | 413 pass / 0 fail |
| Ticketing.Catalog.Tests | `dotnet test production/Ticketing.sln` | 116 pass / 0 fail |
| Ticketing.InventoryBooking.Tests | `dotnet test production/Ticketing.sln` | 179 pass / 0 fail |
| Ticketing.MapDefinition.Tests | chạy riêng (**không có trong solution**) | 65 pass / 0 fail |
| Ticketing.Media.Tests | chạy riêng (**không có trong solution**) | 107 pass / 0 fail |
| **Tổng** | | **880 pass / 0 fail** |

Chạy solution một mình là xanh toàn bộ. Nếu chạy **song song** các project khác trong lúc đó
thì `Ticketing.InventoryBooking.Tests` có thể rớt 8-83 test, đều với lỗi
`53300: sorry, too many clients already` — xem gate 5.

`git diff --check`: sạch. Build: 0 error; 0 warning trong code của task này (còn 1 warning
`xUnit2029` có sẵn ở `MigrationCutoverTests.cs:71`, không thuộc task này).

### Về độ ổn định của test — nói thẳng

Lần chạy đầu tiên của `Ticketing.InventoryBooking.Tests` với các test mới **đã fail** (8 case,
tập case thay đổi giữa các lần chạy: `BookingInternalEndpointTests` → `EventPublishedConsumerTests`
→ `BookingBuyerConsentTests`). Đã điều tra:

- từng lớp test đều **pass khi chạy riêng**;
- các fixture dùng database khác nhau (`ticketing_test`, `ticketing_inv_test`,
  `ticketing_booking_api_test`, `ticketing_confirm_test`, `ticketing_booking_migration_test`);
- parallelization đã tắt cấp assembly.

Sau khi sửa lỗi `ReverseProxy` nêu ở mục 2 (có liên quan vì nó làm **thay đổi hành vi của host
dùng chung** giữa các test), đã chạy `Ticketing.InventoryBooking.Tests` **4 lần liên tiếp và
toàn bộ đều pass 178/178**. Tuy nhiên **không tìm được nguyên nhân gốc có bằng chứng**, nên
đây là điểm cần theo dõi, không phải kết luận "đã xử lý xong". Nếu gặp lại, hãy bắt log từ
lần chạy fail thay vì chạy lại.

---

## 5. Gate còn mở

1. **Chính sách lưu giữ/xoá PII chưa được định nghĩa.** Đã ghi buyer + consent nhưng chưa có
   thời hạn lưu, quyền truy cập nội bộ, hay nghĩa vụ xoá. **Không tuyên bố đã tuân thủ** pháp
   luật — repo chưa định nghĩa chính sách đó. Cần chủ repo + tư vấn pháp lý.
2. **Migration chưa được áp dụng ở môi trường dùng chung/đích.** Chỉ mới tạo và test trên
   database test. Thứ tự triển khai đề xuất ở mục 1.
3. **`ReverseProxy` chưa được cấu hình cho compose.** Không cấu hình thì mọi người dùng bị gộp
   về IP của container nginx và ngưỡng theo IP mất tác dụng. Xem mục 2.
4. **Rate limiter chỉ có hiệu lực trong một tiến trình.** N replica ⇒ ngưỡng thực tế ×N. Cần
   store dùng chung (Redis) để giới hạn toàn cục; repo chưa có.
5. **Flakiness của `Ticketing.InventoryBooking.Tests` — đã khoanh vùng, có giảm thiểu cấu hình;
   chưa tái hiện sau sửa nên chưa xác nhận hết lỗi.**
   - **Phạm vi xác minh**: các đường dẫn và dòng dưới đây là bằng chứng tĩnh có thể kiểm tra
     tại commit `8414eef`. Số lần fail và số liệu `pg_stat_activity` là ghi nhận từ các lần
     chạy đã diễn ra, không phải kết quả tái chạy trong báo cáo này; TRX tương ứng không được
     lưu trong repo. Vì vậy chúng xác nhận mẫu quan sát, không xác nhận nguyên nhân.
   - **Không liên quan** tới thay đổi rate limiter: `BookingPublicApiFixture` tự dựng host riêng
     và **không** đăng ký rate limiting: middleware của fixture chỉ gọi
     `UseAuthentication()` / `UseAuthorization()` tại
     `production/tests/Ticketing.InventoryBooking.Tests/BookingPublicApiFixture.cs:363-364`.
     Có thể đối chiếu với đăng ký `AddRateLimiter` trong `production/backend/Program.cs:118`
     và middleware production quanh dòng 309-326. Host fixture không chạy `Program.cs`, nên
     thay đổi thứ tự middleware production và `BookingRateLimiter.cs` không nằm trên đường chạy
     này.
   - **Lỗi quan sát được** là `Npgsql.PostgresException 53300: sorry, too many clients already`
     (lấy từ TRX của một lần chạy 8/179 fail; tất cả test fail đều có lỗi này).
   - **Chạy một mình**: 8/179 fail ở một lần; các lần khác 179/179 xanh.
   - **Chạy song song project khác**: 83/179 fail, cùng dấu hiệu.
   - **Số liệu môi trường**: `max_connections = 100` (truy vấn trực tiếp; `docker-compose.yml`
     không override, nên đây là mặc định của image Postgres). `AssemblyInfo.cs` của project đã
     **tắt parallel test với đúng lý do này** (comment dòng 3: "tránh vượt max_connections
     Postgres (100)").
   - **Rủi ro cấu hình**: Npgsql gộp pool theo *đúng chuỗi kết nối*. Các fixture dùng chuỗi
     khác nhau (khác hậu tố pool size, `Host=localhost` vs `Host=127.0.0.1`, khác database) nên
     **mỗi chuỗi là một pool riêng**, các trần khai báo không cộng dồn:
     `BookingTestFixture` / `InventoryTestFixture` / `MapDefinitionTestFixture` = 50;
     `AvailabilityNotifyIntegrationTests` / `SseEndpointTests` = 20; `DbConstraintViolationTests`
     = 10; `BookingBuyerConsentMigrationTests` = `Pooling=false`;
     **`BookingPublicApiFixture` không khai báo pool size → mặc định Npgsql = 100, tức bằng đúng
     trần của server**.
     Các khai báo có thể đối chiếu tại `BookingTestFixture.cs:27-28`,
     `InventoryTestFixture.cs:24`, `MapDefinitionTestFixture.cs:37`,
     `AvailabilityNotifyIntegrationTests.cs:26`, `SseEndpointTests.cs:30`,
     `DbConstraintViolationTests.cs:11`, `BookingBuyerConsentMigrationTests.cs:25-27` và
     `BookingPublicApiFixture.cs:54-56`. Fixture public API dùng default connection string
     `Host=127.0.0.1;...;Database=ticketing_booking_api_test`, trong khi fixture booking thường
     dùng `Host=localhost;...;Database=ticketing_test`.
   - **Cách agent khác có thể kiểm tra lại dữ kiện tại checkout**: `git rev-parse --short HEAD`
     để xác nhận commit; `rg -n "UseAuthentication|UseAuthorization|AddRateLimiter"`
     trên hai file nêu trên để xác nhận phạm vi middleware; `rg -n "Maximum Pool Size|Pooling=false|ConnectionString ="`
     trong thư mục test để đối chiếu bảng pool; và `docker exec <postgres-container> psql -U postgres
     -tAc "SHOW max_connections;"` để đọc giới hạn server hiện tại. Để xác nhận số liệu sự cố,
     cần TRX/log gốc của đúng lượt chạy: số 8/179 và 83/179 không thể được suy ra từ source.
     Để đo đỉnh hoạt động, cần lấy mẫu `SELECT count(*) FROM pg_stat_activity;` lặp trong lúc
     chạy; kết quả một lần chạy sạch đã ghi nhận 23/100 cùng 179/179 pass, không có 53300.
   - **Phần chưa rõ, không được nói quá**: ở một lần chạy sạch có mẫu `pg_stat_activity` đỉnh
     chỉ **23/100** và kết quả 179/179 xanh, **không** có 53300. Nghĩa là chuỗi "tổng trần pool
     vượt 100 ⇒ cạn connection" là **giả thuyết hợp lý chứ chưa phải chuỗi nhân quả đã chứng
     minh**; điều kiện khởi phát cụ thể chưa bắt được.
   - **Giảm thiểu đã áp dụng sau commit `8414eef`**: `BookingPublicApiFixture` hiện ép
     `MaximumPoolSize=20` và `ConnectionIdleLifetime=60` trên cả chuỗi mặc định lẫn biến môi
     trường tại `BookingPublicApiFixture.cs:54-59`. Việc này giới hạn pool bất thường từng có
     mặc định 100; chưa tái chạy để xác nhận hết lỗi và không chứng minh đó là nguyên nhân.
     Còn đề xuất thống nhất `Host=` để tránh pool tách rời và tránh chạy song song nhiều project
     test trên cùng server. Tăng `max_connections` chỉ nên là biện pháp cuối cùng — nó che triệu
     chứng chứ không xử lý việc mỗi chuỗi kết nối là một pool riêng.

   Bài học vận hành (xảy ra hai lần trong vòng sửa review này): hai test read/write **fail khi
   build bị cũ** — `Move-Item` giữ timestamp cũ nên MSBuild bỏ qua biên dịch lại, và test chạy
   đúng DLL của code lỗi. Lần này nặng hơn: dùng `git checkout -- <file>` để hoàn tác thử
   nghiệm đã **xoá mất** toàn bộ sửa đổi chưa commit trong file đó, và mất tiếp ~20 phút đi
   tái tạo. Bài học: thử nghiệm tạm **không được** dùng `git checkout` trên file đang sửa;
   phải dùng `edit` để hoàn tác, và luôn `-t:Rebuild` trước khi tin kết quả test.
6. **Chưa chạy E2E.** Không có bằng chứng luồng đầy đủ từ UI.
7. **Chưa có bằng chứng payment sandbox.** Không gọi gateway trong task này và không sửa
   gateway. **Không tuyên bố payment sandbox pass.**
8. **Chưa có smoke test qua reverse proxy thật.** Cấu hình `ReverseProxy` chỉ được kiểm ở
   mức host + header giả mạo, chưa chạy qua nginx/container thật.
9. **Luồng late-success/refund chưa có test khẳng định ở cấp DB** rằng nó không tiêu thụ cùng
   một allocation với settlement (mục 3).
10. **Chưa kiểm thứ tự khoá dưới tải nặng** giữa settlement và cancel/expiry.
