# Cache, Outbox và RabbitMQ trong development / trước pre-production

Repo chưa có production thực tế. Cấu hình bên dưới dành cho Compose development; các mặc định retention là giá trị kỹ thuật để kiểm thử, chưa phải chính sách production hoặc pháp lý.

## Luồng đã xác minh và thay đổi mới

| Khu vực | Đã có trong source | Bổ sung trong nhánh này |
| --- | --- | --- |
| Catalog | Submit/review/cancel event, cancel show và close ticket type ghi Outbox qua callback transaction của repository | Giữ transaction path hiện có |
| Payment | Settlement, refund và late success dùng connection/transaction của cross-module unit of work; refund request cũng ghi trong transaction | `payment.confirmed` luôn đi Outbox → queue phát hành vé riêng; queue copy payment events vẫn là tùy chọn |
| Ticket | `TicketIssuer` ghi vé, `ticket.issued` và Inbox trên transaction chung; ID vé xác định từ order item và ordinal | Consumer RabbitMQ riêng, manual ACK sau commit, retry TTL/DLQ và metrics |
| Media | `media.deleted` / `media.ready` ghi qua `CommitWithOutboxAsync` | Giữ transaction hiện có |
| Identity | Register/profile và đổi/reset password ghi Outbox trong transaction; resend/reset-request/admin profile replay chỉ phát yêu cầu, không cần transaction nghiệp vụ mới | Giữ transaction hiện có |
| Cache quyền | Memory cache, TTL mặc định 120 giây, role snapshot theo version và user tag invalidation sau commit | Redis dùng chung trong Compose; đối chiếu cả quyền trực tiếp với DB khi cache hit |
| Outbox vận hành | Lease/heartbeat, retry/quarantine, replay/dismiss có audit, backlog/oldest-pending/quarantine metric và alert | Retention opt-in, counter insert/publish/fail và metric retention |
| Rabbit notification | Durable queue/message, retry queues, DLQ publish-confirm trước ACK, dedup theo message ID | Retry kết nối ban đầu/channel, backoff có cancellation, dừng rõ với lỗi cấu hình cố định |
| Publisher | Message ID do caller truyền và confirms cho đường có ID | Confirms + mandatory cho mọi publish, timestamp AMQP và trả lỗi khi unroutable |
| Monitoring | Prometheus/Alertmanager/OTel Collector đã nằm trong Compose | Scrape plugin RabbitMQ trực tiếp và alert DLQ depth/head age/unknown age/scrape failure |

## Chạy Redis và RedisInsight

1. Nếu chưa có, copy `production/.env.example` thành `production/.env`. File `.env` ở mọi cấp đã được Git ignore. Điền `REDIS_PASSWORD` bằng giá trị riêng; không dùng giá trị thật trong file mẫu hoặc commit. Có thể sinh bằng PowerShell:

   ```powershell
   [Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
   ```

2. Từ repo root:

   ```powershell
   docker compose --env-file production/.env -f production/docker-compose.yml up -d redis redisinsight
   docker compose --env-file production/.env -f production/docker-compose.yml up -d --build backend
   ```

   Backend Compose chọn `Cache__Provider=Redis`, endpoint `redis:6379`, password từ `REDIS_PASSWORD`. Backend chờ container Redis được khởi động, không chờ cache healthy; khi Redis chưa sẵn sàng, adapter đọc nguồn DB. RedisInsight chờ Redis healthy. Redis không publish port ra host; RedisInsight được preconfigure bằng DNS `redis`, port `6379` và cùng credential qua environment. Không in `docker compose config` có đầy đủ secret vào log/ticket; dùng `config --quiet` để kiểm tra cấu hình.

3. Mở [RedisInsight local](http://localhost:5540), hoặc port `REDISINSIGHT_HOST_PORT` đã đặt. Dashboard chỉ bind `127.0.0.1`. Lần đầu cần hoàn tất màn hình điều khoản trong UI; RedisInsight chỉ import kết nối preconfigured sau khi người dùng chấp nhận điều khoản. Nếu cần thêm kết nối thủ công, dùng host **redis**, port **6379**, username mặc định và password từ `.env`; `localhost` bên trong RedisInsight không phải Redis service.

Redis dùng image `redis:7.4.6-alpine`, giới hạn `128mb`, eviction `allkeys-lru`, tắt RDB/AOF. RedisInsight dùng image chính thức `redis/redisinsight:3.8.0`, không lưu volume cấu hình. Recreate dashboard có thể cần chấp nhận điều khoản/thiết lập lại UI; không có encryption key/password trong source. Redis chỉ chứa cache tái tạo được, không giữ trạng thái nghiệp vụ, rate limiter hoặc session. RedisInsight không thay metrics, alert hay health check.

Ngoài Compose, `appsettings.json` chọn `Cache:Provider=Memory` tường minh cho chạy đơn tiến trình/test. Muốn dùng Redis khi chạy backend từ host phải tự cung cấp endpoint truy cập được và `Cache__Provider=Redis`, `Cache__Redis__Configuration`, `Cache__Redis__Password`; Compose không mở port Redis để phục vụ việc này.

## Ngữ nghĩa và khi Redis lỗi

`RedisCacheStore` giữ interface get/set/get-or-create/remove/remove-by-tag. JSON serializer bật `IncludeFields` để giữ `ValueTuple` của snapshot quyền. Cache null và giá trị mặc định vẫn được phân biệt với miss trong get-or-create. Factory có thể chạy đồng thời trên nhiều instance; không có distributed lock.

Absolute/sliding expiration được giữ; nếu caller không đặt expiration thì entry có TTL 120 giây. `Size` là tùy chọn của MemoryCache; Redis được giới hạn bởi `maxmemory`. Tag dùng token ngẫu nhiên có TTL bằng thời gian sống còn cần thiết của entry, không dùng Set thành viên lịch sử. Remove tag xóa marker; entry cũ thành miss ở lần đọc tiếp theo. Marker hết hạn/eviction cũng tạo miss, và token mới không làm entry cũ sống lại. Sliding reads gia hạn TTL marker cần thiết. Script dùng Redis standalone trong Compose; cần thiết kế lại key slots trước khi cân nhắc Redis Cluster.

Thiếu endpoint hoặc provider sai gây lỗi cấu hình rõ ràng. Khi đã chọn Redis, ứng dụng tiếp tục dùng Redis adapter: lỗi Redis trở thành miss hoặc bỏ qua cache write/invalidation; đọc lại nguồn có thẩm quyền, không chuyển sang MemoryCache. Factory và lỗi DB ở ngoài catch Redis nên vẫn nổi lên. Không xác minh được quyền thì không trả permission set được cấp quyền.

Role assignments/version và quyền trực tiếp của user được đối chiếu với DB cả khi cache hit. Điều này bảo vệ trường hợp invalidation thất bại trong lúc Redis lỗi rồi Redis reconnect với entry cũ. Các mutation vẫn invalidation theo user tag sau commit. TTL quyền mặc định tiếp tục là 120 giây. Việc kiểm tra quyền trực tiếp thêm một truy vấn DB trên cache hit; cần đo tải thực tế.

Meter `Ticketing.Infrastructure.Cache` xuất `cache_hit_total`, `cache_miss_total`, `cache_redis_error_total`, `cache_fallback_total`. Error/fallback chỉ có label cố định `operation=get|set|invalidate`; fallback đếm cả lần bỏ qua write/invalidation, không chỉ source read. Log Redis được giới hạn một lần/30 giây cho mỗi adapter, không ghi key, user ID hoặc connection string.

## Outbox retention và replay horizon

Retention mặc định **tắt**. Muốn bật trong Compose, đặt trong `.env`:

```dotenv
OUTBOX_RETENTION_ENABLED=true
OUTBOX_RETENTION_PUBLISHED_DAYS=30
OUTBOX_RETENTION_BATCH_SIZE=500
OUTBOX_RETENTION_MAX_BATCHES_PER_RUN=10
OUTBOX_RETENTION_INTERVAL_SECONDS=3600
```

Các key backend tương ứng là `Outbox:Retention:Enabled`, `PublishedDays`, `BatchSize`, `MaxBatchesPerRun`, `IntervalSeconds`. Worker chỉ xóa `published_at < cutoff`, `quarantined_at IS NULL`, `lease_until IS NULL`, `dismissed_at IS NULL`. Pending/retry/leased/quarantine/dismiss không bị dọn. Mỗi SQL statement xóa tối đa 1000 row và dùng `FOR UPDATE SKIP LOCKED`; mỗi cycle tối đa số batch cấu hình (giới hạn 100). Cancellation dừng giữa batch hoặc hủy lệnh DB; không mở transaction lớn qua nhiều batch.

Index partial `(published_at, id)` được tạo idempotent cùng schema Inbox/Outbox qua `Program.EnsureInboxOutboxTablesAsync` khi `Migrations:ApplyOnStartup=true`; DB hiện có nhận index này ở lần startup có migrations. Dùng rollout schema có kiểm soát trước khi bật retention trên DB lớn: `CREATE INDEX` ban đầu có thể giữ lock. Không có migration đổi trạng thái nghiệp vụ.

Published rows được giữ theo khoảng trên; sau khi bị xóa không còn dùng row đó để điều tra/phát lại. Quarantine không hết hạn tự động, nên replay horizon của quarantine hiện **không giới hạn thời gian**. Source hiện không có job xóa `inbox_messages`; nhánh này giữ nguyên Inbox và admin audit. Không thêm Inbox cleanup 30 ngày: nó sẽ ngắn hơn khả năng replay quarantine. Notification giữ dedup ID xác định và log gửi theo channel; Ticket có ID/ràng buộc nghiệp vụ chống phát vé trùng. Trước khi thêm cleanup bất kỳ bảng idempotency/notification nào, phải chốt replay horizon, bảo toàn dedup tương ứng hoặc từ chối replay quá hạn.

Metric mới: `outbox_written_total` đếm INSERT thành công, kể cả INSERT trong transaction sau đó có thể rollback; đây không phải số commit nghiệp vụ chính xác. `outbox_published_total` chỉ tăng khi acknowledgement DB thành công; `outbox_failed_total` đếm lần publish/ack lỗi. Các gauge backlog/age/quarantine hiện có được tái sử dụng. Retention có `outbox_retention_deleted_total`, `outbox_retention_duration` (giây), `outbox_retention_error_total` và log count/cutoff/error. Không có label theo event/user/payment ID. Đo rate và backlog qua dev/load test trước khi chọn thời hạn lâu dài; chưa có số event/ngày được chứng minh.

## RabbitMQ, DLQ và điều kiện trước pre-production

Notification worker retry lỗi transient ở kết nối/channel với delay 1, 2, 4, 8, 16 rồi tối đa 30 giây; shutdown hủy cả connect và delay. Khi RabbitMQ bị tắt tường minh thì worker không chạy. Lỗi xác thực, endpoint/cấu hình sai hoặc protocol 403/404/405/406/530 được báo lỗi cố định, không retry vô hạn. Connection factory vẫn bật automatic recovery cho mất kết nối sau khi đã connect. Lỗi channel cần channel/consumer mới. Log ghi stage connection/channel/topology/consume để phân biệt nguyên nhân.

Publisher dùng RabbitMQ.Client **7.2.1**, message persistent, confirms + confirmation tracking và `mandatory=true`; BasicReturn/nack làm `BasicPublishAsync` thất bại. `false` được consumer Outbox đổi thành exception để giữ retry/quarantine; cancellation không bị đổi thành publish thành công. Ticket issuance luôn truyền stable message ID là Outbox ID. Queue copy `ticketing.payment.events` vẫn độc lập và có thể tắt; dedicated worker chỉ nghe `ticketing.ticket-issuance`.

Ticket worker dùng manual ACK sau khi transaction tickets + Inbox commit; duplicate được nhận diện bởi Inbox theo consumer name và message ID. Lỗi tạm thời publish lại vào retry queue với publisher confirm trước ACK gốc; lỗi permanent hoặc hết lượt thử đi DLQ theo cùng nguyên tắc. Message ID, correlation ID và timestamp được giữ. Đây là at-least-once; unique ticket key và transactional Inbox bảo vệ side effect trong PostgreSQL.

Compose bật plugin management/prometheus/shovel/shovel_management bằng `production/observability/rabbitmq-enabled-plugins`. Port metrics `15692` chỉ dùng trong mạng Docker; Prometheus scrape `/metrics/detailed` với hai family `queue_coarse_metrics`, `queue_metrics`, chỉ giữ ba DLQ có tên cố định gồm `ticketing.ticket-issuance.dlq`. Các alert: `RabbitMqDlqMessagesPresent`, `RabbitMqDlqHeadMessageTooOld`, `RabbitMqDlqHeadAgeUnknown`, `RabbitMqDlqScrapeUnavailable`.

Head age dùng AMQP timestamp từ producer, bao gồm thời gian ở main/retry queue, không phải thời gian chính xác nằm trong DLQ. Queue FIFO không bảo đảm head là message có timestamp cũ nhất; message legacy/external thiếu timestamp có cảnh báo unknown age. Trước pre-production phải kiểm tra scrape thật, thử alert đến người nhận, đo backlog/latency khi Redis hoặc RabbitMQ gián đoạn, và duyệt ngưỡng 15 phút cùng owner.

Owner theo vai trò, triage/replay/dismiss và phê duyệt được mô tả trong [runbook DLQ](queue-dlq-quarantine.md). Production còn cần chốt retention/pháp lý, dung lượng/HA/backup, replay horizon, provider idempotency và owner/contract/payment consumer trước khi bật fanout.

## Kiểm tra

Backend test chạy qua `scripts/test.ps1`, mỗi suite một process. SDK cần .NET 10. Các test Redis/Rabbit thật chỉ chạy khi đặt endpoint của **dịch vụ kiểm thử local riêng**:

```powershell
$env:TEST_REDIS = '127.0.0.1:16379'
$env:TEST_RABBITMQ = 'amqp://guest:guest@127.0.0.1:15673/'
$env:TEST_POSTGRES = '<connection string của database test local riêng>'
.\scripts\test.ps1 -Logger 'console;verbosity=normal'
```

Không trỏ các biến test vào dữ liệu đang sử dụng. Redis test dùng prefix ngẫu nhiên; Outbox retention PostgreSQL dùng schema riêng; Rabbit test khai báo queue/consumer và gửi message vào broker test. Nếu không đặt endpoint Redis/Rabbit, test tích hợp tương ứng được báo skipped, không tính là đã kiểm tra dịch vụ thật. Unit test lỗi Redis/cancellation và Memory retention không cần các service này.

## Kết quả xác minh ngày 2026-10-22

Build backend thành công. Host ban đầu chỉ có SDK .NET 9; đã dùng SDK 10.0.402 cài riêng tại `.codex-scratch/dotnet` (Git ignore), runtime test 10.0.13. Không thay SDK hệ thống. Lệnh chạy suite là `scripts/test.ps1 -Logger 'console;verbosity=normal'`; mỗi assembly chạy trong process riêng. Bảng dưới dùng kết quả cuối của từng suite, bao gồm lần chạy lại API và Notification sau sửa test/cancellation.

| Suite | Passed / total | Kết quả |
| --- | --- | --- |
| Ticketing.Admission.Tests | 86 / 86 | Pass |
| Ticketing.Catalog.Tests | 158 / 180 | 22 lỗi đã có trên commit gốc |
| Ticketing.MapDefinition.Tests | 66 / 66 | Pass |
| Ticketing.Media.Tests | 127 / 127 | Pass |
| Ticketing.Notification.Tests | 74 / 74 | Pass, gồm redelivery qua RabbitMQ local thật và email giả lập |
| Ticketing.Api.Tests | 715 / 715 | Pass, gồm Redis hai client, lỗi Redis/DB, retention PostgreSQL, worker reconnect/channel recovery và unroutable publish |
| Ticketing.InventoryBooking.Tests | 225 / 226 | 1 lỗi đã có trên commit gốc |
| Ticketing.OrganizerCenter.Tests | 51 / 51 | Pass |
| Tổng | **1502 / 1525** | **23 lỗi baseline; không tuyên bố toàn bộ backend pass** |

Đã đối chiếu một checkout tách biệt của commit gốc `a2c08af`: suite Catalog tái hiện đúng cùng 22 tên test lỗi. InventoryBooking tái hiện lỗi `EventPublishedConsumerTests.Handle_ProvisioningFailure_RollsBackEarlierTicketsAndInboxMark`: test mong `InvalidOperationException` nhưng consumer hiện từ chối payload phân bổ trùng ghế bằng `OutboxPermanentException`. Các lỗi này được giữ nguyên ngoài phạm vi cache/retention/RabbitMQ. Có **15 test mới**, tất cả pass; test cache hit cũ được cập nhật để xác nhận kiểm tra quyền trực tiếp từ nguồn.

Kiểm tra vận hành local cũng đã thực hiện:

- `docker compose ... config --quiet` hợp lệ; Redis/RedisInsight chạy bằng project Compose kiểm thử riêng.
- RedisInsight health `up`, port dashboard chỉ bind `127.0.0.1`, Redis không có host port. Client đi kèm RedisInsight kết nối qua DNS `redis` và password từ env trả `PONG`. Không tự chấp nhận điều khoản RedisInsight; import kết nối trong UI còn cần người dùng hoàn tất màn hình điều khoản lần đầu.
- `promtool check config` hợp lệ với 42 alert rules; `promtool test rules rabbitmq-alerts.test.yml` pass cho depth, head age, unknown age và scrape failure.
- Broker kiểm thử thật trả `rabbitmq_detailed_queue_messages = 1` cùng head timestamp hợp lệ sau khi publish một fixture local vào DLQ.
- `git diff --check` không có lỗi whitespace. Container và checkout kiểm thử tạm đã được dọn; log còn trong `.codex-scratch/readiness-*.log` bị ignore.

NuGet vẫn phát cảnh báo bảo mật đã có ở AngleSharp 0.17.1, HtmlSanitizer 8.0.744 và ImageSharp 3.1.8. Cần xử lý các cảnh báo và 23 test baseline trước khi đánh giá pre-production. Chưa xác minh alert delivery tới một người nhận thực, tải nhiều instance hoặc failover Redis/broker; không khẳng định sẵn sàng production.

Tham khảo API đã dùng: [RabbitMQ .NET client guide](https://www.rabbitmq.com/client-libraries/dotnet-api-guide), [confirms tutorial](https://www.rabbitmq.com/tutorials/tutorial-seven-dotnet), [collector metric RabbitMQ 4.3.6](https://github.com/rabbitmq/rabbitmq-server/blob/v4.3.6/deps/rabbitmq_prometheus/src/collectors/prometheus_rabbitmq_core_metrics_collector.erl), [RedisInsight Docker](https://redis.io/docs/latest/operate/redisinsight/install/install-on-docker/), [RedisInsight configuration](https://redis.io/docs/latest/operate/redisinsight/configuration/).
