# Runbook xử lý Outbox quarantine và RabbitMQ DLQ

**Phạm vi:** Notification, Media, ticket issuance, payment event copy và Outbox worker.
**Mục tiêu:** xác định nguyên nhân, giữ nguyên message khi điều tra, replay có kiểm soát và xác nhận xử lý xong.

## 1. Phân biệt các hàng đợi

| Luồng | Nơi lưu | Retry hiện tại | Cảnh báo hiện có |
| --- | --- | --- | --- |
| Outbox quarantine | PostgreSQL `outbox_messages` | Retry tăng dần, tối đa 8 lần theo mặc định; lỗi vĩnh viễn vào quarantine ngay | Có metric và alert theo nhóm `money`, `notification`, `other` |
| Generic notification | RabbitMQ | `30s` → `2m` → `10m`, sau đó vào DLQ; lỗi vĩnh viễn vào DLQ ngay | Có scrape broker và alert DLQ depth/head age/unknown age |
| Video transcode | RabbitMQ | Queue retry TTL `60s`; mặc định tối đa 5 lần, sau đó vào DLQ | Có scrape broker và alert DLQ depth/head age/unknown age |
| Ticket issuance | RabbitMQ `ticketing.ticket-issuance`; message retry TTL mặc định `10s`, tối đa 5 lần, sau đó `ticketing.ticket-issuance.dlq` | Outbox PostgreSQL retry publish; worker retry transient | Có scrape, DLQ alert, worker health và backlog/unacked metrics |
| Payment event copy | RabbitMQ `ticketing.payment.events` | Outbox PostgreSQL retry việc publish sang RabbitMQ | Queue tùy chọn, không phải nguồn phát hành vé và không phải DLQ |

Outbox quarantine và RabbitMQ DLQ là hai cơ chế khác nhau. Outbox replay qua API sẽ mở lại cùng bản ghi PostgreSQL. RabbitMQ replay chuyển message từ DLQ về queue chính. Không sửa trực tiếp bảng hoặc xóa message để “dọn cảnh báo”.

Media có một trường hợp đặc biệt: body JSON hợp lệ nhưng giá trị `null` được worker ACK và ghi warning; message đó không xuất hiện trong DLQ. JSON hỏng hoặc lỗi transcode đi theo retry rồi mới vào DLQ.

## 2. Xác nhận tình trạng và lưu dấu vết

Ghi lại thời điểm UTC, alert/incident ID, queue hoặc event type, số message trước khi thao tác, `messageId`/`correlationId` nếu có, phiên bản backend và người xử lý. Payload có thể chứa thông tin cá nhân hoặc dữ liệu thanh toán; chỉ đọc trong công cụ được bảo vệ và không chép payload thô vào ticket/chat.

Tại repository root, các lệnh chỉ đọc sau kiểm tra container, queue depth và log:

```powershell
docker compose -f production/docker-compose.yml ps
docker compose -f production/docker-compose.yml exec rabbitmq rabbitmq-diagnostics status
docker compose -f production/docker-compose.yml exec rabbitmq rabbitmqctl list_queues name messages_ready messages_unacknowledged consumers arguments
docker compose -f production/docker-compose.yml exec rabbitmq rabbitmq-plugins list -e
docker compose -f production/docker-compose.yml logs --since 30m backend | Select-String -Pattern 'quarantin|notification.generic-request|media.video.transcode|retry|outbox'
```

RabbitMQ Management UI local: `http://localhost:15672`. Dùng credential từ `production/.env` (`RABBITMQ_USER` / `RABBITMQ_PASSWORD`); nếu không có file `.env`, Compose dùng credential mặc định dành cho local. Broker và UI trong Compose chỉ bind loopback. Môi trường khác phải dùng đường truy cập quản trị được phê duyệt.

Prometheus local: `http://localhost:9090/alerts`; Alertmanager local: `http://localhost:9093`. Các port có thể được override trong `production/.env`.

## 3. Xử lý Outbox quarantine

Các API thao tác nằm dưới `/api/v1/outbox` và yêu cầu policy `PrivilegedMfa`. Dùng token của tài khoản vận hành đã qua MFA; backend lấy actor từ token và yêu cầu lý do thao tác dài 1–1000 ký tự.

1. Liệt kê quarantine: `GET /api/v1/outbox/quarantine?take=50&skip=0`.
2. Ghi lại `id`, `eventType`, `aggregateType`/`aggregateId`, `attempts`, `quarantineReason`, `correlationId`; xem audit trước đó bằng `GET /api/v1/outbox/quarantine/{id}/actions`.
3. Tìm nguyên nhân trong log theo message/correlation ID. Với `payment.confirmed` hoặc `payment.refunded`, kiểm tra payment, order, ticket/refund và reconciliation trước khi replay. Các event này phát alert critical. Outbox replay của `payment.confirmed` gửi event lại tới queue phát hành vé; không phát vé qua API thao tác tay.
4. Chỉ sau khi đã sửa nguyên nhân và xác nhận side effect nghiệp vụ an toàn, replay đúng một ID:

   ```http
   POST /api/v1/outbox/quarantine/{id}/replay
   Content-Type: application/json

   { "reason": "INC-1234: fixed consumer configuration; payment state reconciled" }
   ```

   API trả `202 Accepted`: message được đưa lại vào backlog, không có nghĩa consumer đã xử lý xong. Replay đặt lại attempts, xóa trạng thái quarantine và ghi actor/lý do vào admin action log.

5. Theo dõi `GET /api/v1/outbox/backlog`, `GET /health/outbox`, `outbox_oldest_pending_age` và `outbox_quarantined_count`. Xác nhận log consumer thành công và kiểm tra lại `GET /api/v1/outbox/quarantine/{id}/actions`.
6. Chỉ dùng `POST /api/v1/outbox/quarantine/{id}/dismiss` khi event đã được chứng minh là không còn cần xử lý hoặc đã được khắc phục bằng quy trình nghiệp vụ có audit. Dismiss không phải replay và không hoàn tác side effect.

Không chạy `UPDATE`/`DELETE` trực tiếp trên `outbox_messages`. Nếu event liên quan tiền, xử lý theo runbook payment và nhờ owner Payment duyệt trước khi replay hoặc dismiss.

## 4. Điều tra và replay RabbitMQ DLQ

Queue chính và retry tương ứng:

| DLQ | Queue chính | Retry |
| --- | --- | --- |
| `notification.generic-request.dlq` | `notification.generic-request` | `notification.generic-request.retry.30s`, `.retry.2m`, `.retry.10m` |
| `media.video.transcode.dlq` | `media.video.transcode` | `media.video.transcode.retry` |
| `ticketing.ticket-issuance.dlq` | `ticketing.ticket-issuance` | `ticketing.ticket-issuance.retry` (per-message TTL từ `RabbitMq:TicketIssuance:RetryDelaySeconds`) |

Trước khi replay, xác định lỗi là transient hay permanent từ log và message metadata. Sửa nguyên nhân trước (provider, cấu hình, template/payload, storage hoặc ffmpeg). Không replay payload sai hoặc message đã hết hạn nghiệp vụ.

### Replay toàn bộ DLQ đã phân loại

Ứng dụng chưa có API replay RabbitMQ DLQ theo từng message. Có thể dùng dynamic Shovel cho **toàn bộ message đang có trong một DLQ duy nhất** sau khi xác nhận rằng tất cả message trong queue đó đều an toàn để thử lại. Shovel không lọc message; nếu DLQ đang trộn lỗi permanent và transient, dừng tại đây và chuyển cho engineering để làm replay chọn lọc.

1. Ghi lại `messages_ready` của DLQ và queue chính; xác nhận consumer backend khỏe và nguyên nhân đã được sửa. Không chạy đồng thời hai shovel từ cùng một DLQ.
2. Kiểm tra plugin `rabbitmq_shovel` và `rabbitmq_shovel_management` đã bật. Broker local đang chạy hiện chưa bật hai plugin này; trong local có thể bật bằng `docker compose -f production/docker-compose.yml exec rabbitmq rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management`. Production cần người có quyền quản trị broker bật plugin theo change process; không thay đổi plugin production tùy tiện trong incident.
3. Trong RabbitMQ Management UI, mở **Admin → Shovel Management → Add a new shovel**. Tạo tên duy nhất có incident ID, dùng cùng vhost/cluster cho hai đầu, và lấy URI từ secret store. Cấu hình:

   | Trường | Giá trị |
   | --- | --- |
   | `src-protocol` / `dest-protocol` | `amqp091` |
   | `src-queue` | Tên DLQ ở bảng trên |
   | `dest-queue` | Queue chính tương ứng |
   | `dest-predeclared` | `true` khi đích là `media.video.transcode` |
   | `ack-mode` | `on-confirm` |
   | `src-delete-after` | `queue-length` |
   | `src-prefetch-count` | `1` |

   Với Media, `dest-predeclared=true` yêu cầu Shovel chờ queue đích đã tồn tại thay vì tự khai báo queue với arguments mặc định; `VideoTranscodeWorker` khai báo `media.video.transcode` cùng dead-letter arguments. Với ticket issuance, để worker tạo queue trước khi chạy shovel; xác nhận `MessageId` được giữ. Inbox theo message ID và unique ticket keys bảo vệ replay trùng.

   `on-confirm` chỉ ACK message nguồn sau khi broker đích xác nhận publish. `queue-length` giới hạn shovel vào số message có trong DLQ lúc shovel bắt đầu. Cấu hình này chuyển message và giữ message properties; khi ticket message vào DLQ, worker bỏ retry-attempt header để replay có ngân sách retry mới.

4. Theo dõi trạng thái tại **Admin → Shovel Status** và đọc lại queue depth. Nếu plugin đã bật, trạng thái cũng xem được bằng `docker compose -f production/docker-compose.yml exec rabbitmq rabbitmqctl shovel_status --formatter=pretty_table`. Không tạo shovel thứ hai nếu shovel đầu chưa hoàn tất. Nếu shovel báo lỗi, giữ nguyên tình trạng, kiểm tra status/log và escalate tới RabbitMQ operator; không purge queue.
5. Sau khi shovel tự kết thúc, xác nhận DLQ giảm đúng số lượng đã ghi nhận, queue chính được drain, và worker xử lý thành công. Với Media, kiểm tra asset đạt `Ready`; với notification, xác nhận log xử lý và trạng thái notification; với ticket issuance, đối chiếu số ticket theo order và trạng thái Inbox. Ghi số liệu trước/sau, shovel ID và kết quả vào incident.

Shovel là at-least-once: có thể chuyển trùng trong một số lỗi kết nối. Notification có dedup theo message ID (hoặc correlation ID/hash fallback); Media bỏ qua asset đã `Ready`. Vẫn phải kiểm tra side effect trước/sau replay. Nếu shovel còn tồn tại sau khi hoàn tất, xác nhận không còn chuyển message rồi xóa shovel tại **Admin → Shovel Status**.

Không dùng `purge_queue`, không xóa queue, và không lấy message với chế độ ACK để chỉ xem nội dung. Replay một phần DLQ hiện chưa được hỗ trợ an toàn bằng giao diện ứng dụng.

## 5. Alert và xác nhận đóng incident

Prometheus hiện có các alert outbox: `OutboxWorkerDisabled`, `OutboxWorkerPollStale`, `OutboxWorkerMetricMissing`, `OutboxOldestPendingTooOld`, `OutboxMoneyMessageQuarantined` (critical), và `OutboxNonMoneyMessageQuarantined` (warning). Metric quarantine được nhóm thành `money`, `notification`, `other`.

Compose cấu hình plugin `rabbitmq_prometheus` và Prometheus scrape trực tiếp `rabbitmq:15692/metrics/detailed`. Alert `RabbitMqDlqMessagesPresent`, `RabbitMqDlqHeadMessageTooOld`, `RabbitMqDlqHeadAgeUnknown`, `RabbitMqDlqScrapeUnavailable` theo dõi mọi queue có tên kết thúc bằng `.dlq`, gồm cả `DeadLetterQueue` tùy chỉnh. Worker xuất backlog, unacked, processed, duplicate, retry, DLQ và payment-to-ticket delay metrics; readiness endpoint là `/health/ready`. Head age tính từ AMQP timestamp của producer, không phải tuổi chính xác trong DLQ; message legacy thiếu timestamp cần kiểm tra thủ công. Xác nhận target `ticketing-rabbitmq-dlq` đang UP trước khi suy ra DLQ rỗng. Xem [cache/Outbox readiness](cache-outbox-readiness.md) để biết metric, retention và giới hạn replay.

Incident chỉ đóng khi nguyên nhân đã được khắc phục, backlog/queue depth ổn định hoặc đang giảm, worker tiếp tục xử lý, side effect nghiệp vụ được xác nhận, và actor/lý do/kết quả thao tác đã được lưu trong incident. Với payment, hoàn tất đối chiếu order, ticket và refund trước khi đóng.

## 6. Rollout và rollback ticket issuance

- Deploy API và `ticket-issuance-worker` từ cùng image build. Worker đợi các bảng Ticketing/Booking/Outbox/Inbox tồn tại trước khi consume; API vẫn nhận settlement nếu worker chưa khỏe. Nếu RabbitMQ gián đoạn, Outbox giữ event và retry.
- Theo dõi Outbox backlog/oldest age, worker `/health/ready`, queue backlog/unacked và DLQ. Giữ queue chính/retry/DLQ cùng ledger Outbox/Inbox qua rollout; không đổi tên hoặc purge queue khi rollback.
- Khi rollback API về bản dùng direct Outbox consumer cũ, giữ worker mới chạy để drain message đã được RabbitMQ confirm và Outbox đánh published. Event chưa publish có thể được API cũ xử lý bằng Inbox cũ. Chỉ dừng worker khi queue chính, retry và unacked đều bằng 0 hoặc có worker tương thích khác.
- Không xóa/đổi trạng thái Outbox hoặc Inbox. Queue copy lịch sử `ticketing.payment.events` không được tự chuyển sang ticket worker; xử lý riêng theo hợp đồng cũ.

Các biến queue nằm dưới `RabbitMq:TicketIssuance`: `Queue`, `RetryQueue`, `DeadLetterQueue`, `Prefetch`, `Concurrency`, `MaxRetries`, `RetryDelaySeconds`. Giữ hậu tố `.dlq` khi đổi tên `DeadLetterQueue` để Prometheus scrape và alert được queue đó. Mặc định queue là `ticketing.ticket-issuance`, `.retry`, `.dlq`, concurrency 4, prefetch 16, tối đa 5 lần thử và TTL 10 giây.

## 7. Owner và tham chiếu

- On-call của module sở hữu consumer chịu trách nhiệm phân loại nguyên nhân và xác nhận xử lý message.
- Payment owner duyệt replay/dismiss với event tiền; RabbitMQ operator hỗ trợ shovel, plugin và broker health.
- Incident commander ghi timeline, quyết định replay và escalation; không đưa payload nhạy cảm vào báo cáo.

Tham chiếu: [RabbitMQ dynamic Shovels](https://www.rabbitmq.com/docs/4.3/shovel-dynamic), [observability](../operations/observability.md), [Payment manual review](payment-manual-review.md), [Docker local development](../docker-local-development.md).
