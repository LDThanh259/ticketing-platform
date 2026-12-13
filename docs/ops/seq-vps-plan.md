# Plan triển khai Seq trên VPS Ticketing

## 0. Mục tiêu và quyết định phạm vi

- Gom log có cấu trúc từ **Ticketing.Api** vào một Seq duy nhất để tra cứu theo `CorrelationId`, level, exception và các property nghiệp vụ đã được phép ghi log.
- Đợt 1 chỉ gửi log từ backend API. Frontend/nginx, PostgreSQL, Redis, RabbitMQ và ticket worker để đợt sau.
- Seq dùng volume riêng `/data`; không dùng PostgreSQL hoặc Redis làm storage.
- UI Seq chỉ truy cập qua SSH tunnel hoặc kênh quản trị nội bộ. Không public Seq qua Caddy ở đợt 1.
- Console và file sink hiện tại vẫn hoạt động khi Seq lỗi hoặc bị tắt.

## 1. Gate 0 — License và người dùng

Chốt trước khi code:

- **1 người dùng UI:** Seq Individual, miễn phí, giới hạn 1 user và 50 GB storage.
- **2 người dùng UI trở lên:** dùng Team/trial phù hợp với giấy phép hiện hành. Không dùng chung một tài khoản để né giới hạn user.
- Ghi người sở hữu license, ngày hết hạn trial/subscription và cách xử lý khi trial hết hạn vào runbook vận hành.

## 2. Gate 1 — Capacity và disk

Đây là gate bắt buộc trước khi đưa Seq vào production.

1. Trên VPS, đo và lưu lại `MemTotal`, RAM available, CPU thực tế, filesystem chứa Docker volume và dung lượng trống. Không suy ra từ tên gói “4 GiB”.
2. Đối chiếu với ngân sách hiện tại trong `production/vps/README.md`. Các container đang có tổng trần khoảng 3.200 MiB; phải chừa đủ RAM cho OS, Docker daemon, proxy, page cache và spike.
3. Tài liệu Seq nêu workload nhẹ cần khoảng 2 CPU, 3.5 GB RAM và 50 GB SSD. Số liệu audit gần nhất cho thấy RAM/CPU hiện chưa bận, nhưng disk trống thấp hơn mức tham khảo; cấu hình Seq 512 MiB/0.5 CPU **chỉ được phép dùng cho pilot giới hạn**, không coi là cấu hình production ổn định.
4. Quyết định một trong hai hướng:
   - Khuyến nghị: chạy Seq trên host/VM riêng có disk local và tài nguyên phù hợp.
   - Pilot trên VPS hiện tại: giới hạn thời gian, retention ngắn, giới hạn event rate, theo dõi OOM/RSS/disk liên tục và có điều kiện dừng rõ ràng. Không mở rộng trần tài nguyên khi chưa đo tác động lên API.
5. Không xem swap là thay thế cho capacity phù hợp. Nếu tạo swap, thực hiện thành một thay đổi hạ tầng riêng có backup và kế hoạch rollback.

### Số đo hiện tại

Audit read-only lúc **2026-12-13 19:48 ICT** (`ticketing-vps`):

| Chỉ số | Quan sát | Ý nghĩa |
| --- | ---: | --- |
| RAM tổng | 3.77 GiB | Gần 4 GiB danh nghĩa |
| RAM available | 2.51 GiB | Còn dư ở thời điểm đo; không phải bảo đảm khi tải cao điểm |
| RAM used theo `free` | 1.2 GiB | Mức sử dụng host tại thời điểm đo |
| Swap | 0 | Không có vùng đệm swap khi xảy ra áp lực RAM |
| CPU | 2 vCPU; load average 0.34 / 0.24 / 0.19 (1/5/15 phút) | Tải trung bình thấp; mẫu `vmstat` có 96–100% idle |
| CPU pressure | PSI `some`: 5.96%/10 giây, 2.99%/1 phút, 2.51%/5 phút | Có chờ CPU ngắn, chưa thấy bão hòa trong mẫu này |
| Root filesystem | 29 GiB tổng, 18 GiB dùng, 11 GiB trống (65%) | Với reserve 4 GiB, ngân sách tối đa còn khoảng 7 GiB cho data Seq và tăng trưởng liên quan |
| Inode root | 6% dùng | Chưa phải nút thắt hiện tại |

Các service chính đều đang chạy; backend, worker, Redis, RabbitMQ và PostgreSQL báo healthy. Seq chưa được cài. Mức RSS quan sát gồm API khoảng 410 MiB, worker 194 MiB, RabbitMQ 122 MiB, PostgreSQL 27 MiB và Redis 11 MiB; RAM host còn tính page cache cùng hệ thống/proxy. `docker stats` không đọc được bằng tài khoản audit nên không có chuỗi đo container theo thời gian, và phép đo này không đại diện cho giờ cao điểm.

**Kết luận capacity:** số đo hiện tại ủng hộ một pilot có kiểm soát về RAM/CPU; không ủng hộ cam kết production ổn định. Nếu Seq chạm trần 512 MiB, host vẫn còn khoảng 2 GiB RAM available theo snapshot hiện tại, nhưng tổng hard limit các service hiện có cộng Seq gần sát RAM vật lý. Disk chặt hơn: mức trống hiện tại thấp hơn tài liệu Seq tham khảo 50 GB; sau reserve 4 GiB chỉ khoảng 7 GiB còn lại. Vì vậy nên chuyển Seq sang host riêng nếu cần vận hành lâu dài; nếu pilot tại chỗ thì phải giới hạn retention/ingestion, đo tốc độ tăng disk và đặt ngưỡng dừng trước khi bật sink.

### Điều kiện dừng pilot

Các ngưỡng dưới đây đã được người vận hành duyệt cho lần pilot đầu tiên trên
VPS hiện tại. Khi chạm bất kỳ ngưỡng nào, hành động mặc định là tắt sink ở
backend trước (xóa `SEQ_SERVER_URL`/`SEQ_API_KEY` hoặc tăng
`SEQ_MINIMUM_LEVEL`), recreate riêng backend, xác nhận
`/health/live`/`/health/ready` và Console/File log bình thường; chỉ dừng Seq
sau khi đã xác nhận không cần log đang lưu và không xóa volume `seq-data`
trong rollback thông thường. Ghi lại số đo thực tế 48–72 giờ trước khi xem
xét nới ngưỡng; không tự nâng `mem_limit`/CPU của Seq khi chạm ngưỡng.

| Tín hiệu | Ngưỡng dừng | Ghi chú đo lường |
| --- | --- | --- |
| Seq OOM-kill | **1 lần** | Tắt sink trước, kiểm tra log/OOM, không tự nâng RAM |
| Seq restart lặp | **≥ 3 lần trong 10 phút** | Kiểm tra nguyên nhân khởi động trước khi bật lại |
| Backend health | `/health/live` hoặc `/health/ready` fail sau khi bật sink | Tắt sink ngay; backend không được phụ thuộc availability của Seq |
| RSS Seq | **> 450 MiB trong 10 phút liên tục** | Dưới `mem_limit` 512 MiB; đọc bằng `docker stats`/cgroup, không kết luận bằng một mẫu đơn lẻ |
| RAM available host | **< 800 MiB trong 5 phút liên tục** | Đọc `MemAvailable`/`free -h`; VPS chưa có swap nên dừng sớm |
| Disk trống | **< 6 GB** trên root filesystem hoặc volume chứa `seq-data` | Kích hoạt khi một trong hai chạm ngưỡng |
| Seq tăng disk | **> 600 MB/ngày trong 2 lần đo liên tiếp** | Giảm level hoặc tắt sink; không chờ đủ retention |
| Unindexed backlog | Tồn đọng **> 30 phút** ngoài spike đã ghi nhận | Giảm lượng log trước khi tăng CPU |
| Secret trong log | Phát hiện token, cookie, authorization header, signed URL hoặc payment secret | Tắt sink ngay, rà soát message template/property, không bật lại khi chưa xử lý |

- Không phát hiện secret trong mẫu log đã kiểm tra; nếu phát hiện token,
  cookie, authorization header hoặc signed URL, tắt sink ngay và rà soát lại
  message template/property trước khi bật lại.

## 3. Kiến trúc Compose và network

- Thêm service `seq` vào `production/docker-compose.vps.yml` sau profile
  `seq`, dùng image `datalust/seq` pin bằng digest qua biến `SEQ_IMAGE`.
  Giá trị `datalust/seq:latest` trong Compose chỉ dùng để validate cấu hình
  khi pilot đang tắt; `production/vps/deploy.sh` sẽ từ chối bật pilot nếu
  `SEQ_IMAGE` không phải digest bất biến.
- Dùng volume `seq-data:/data`; không dùng bind mount trên filesystem không được xác nhận là local disk ổn định.
- Gắn Seq và backend vào network nội bộ riêng `seq-ingest`. Backend gửi tới
  `http://seq:5341`; không phụ thuộc vào quy tắc merge ngầm của Compose và
  không gắn Seq vào `admission-proxy`.
- Seq lắng nghe UI/API ở port 80 và ingestion-only ở port 5341. Chỉ publish
  port 80 vào loopback (`127.0.0.1:${SEQ_HOST_UI_PORT:-18081}:80`) nếu cần SSH
  tunnel; không publish port 5341 ra host/public network. Port 5341 chỉ đi
  qua network nội bộ giữa backend và Seq.
- Thêm `restart: unless-stopped`, giới hạn `mem_limit`/`mem_reservation`/
  `memswap_limit` và CPU đã được Gate 1 phê duyệt, cùng logging Docker có
  rotation. Healthcheck của Seq chỉ được bật sau khi probe được xác minh
  trên đúng digest sẽ pin; trước đó giữ `healthcheck.disable: true` thay vì
  giả định image có `curl`/`wget`.
- Backend không có `depends_on: seq`; Seq dừng không được làm backend restart hoặc mất khả năng phục vụ request.
- Bổ sung `seq` vào `config -q` và danh sách `pull` trong
  `production/vps/deploy.sh` chỉ khi `SEQ_DEPLOY_ENABLED=true`. Mặc định
  `SEQ_DEPLOY_ENABLED=false`, `COMPOSE_PROFILES` vẫn rỗng và Seq không được
  pull, validate như service bắt buộc hay khởi chạy.
- Job CI `deploy-vps-compose` truyền `SEQ_DEPLOY_ENABLED` và `SEQ_IMAGE` từ
  **repository variables** xuống remote command của `deploy.sh`.
  Workflow fail sớm nếu gate bật mà digest không đúng định dạng bất biến.
  Admin password hash và API key vẫn chỉ nằm trong `.env.vps` trên VPS; CI
  không ghi đè file env này.

## 4. Authentication và secrets

- Bắt buộc `ACCEPT_EULA=Y`.
- Khởi tạo admin bằng `SEQ_FIRSTRUN_ADMINPASSWORDHASH`, không ghi password thô vào repo hoặc command line.
- Bật xác thực ingestion bằng `SEQ_FIRSTRUN_REQUIREAUTHENTICATIONFORHTTPINGESTION=True`.
- Tạo API key riêng cho backend, chỉ có quyền ingest tối thiểu cần thiết; không dùng password UI trong ứng dụng.
- Ghi rõ các biến `SEQ_FIRSTRUN_*` chỉ có tác dụng khi volume mới được khởi tạo. Volume đã tồn tại phải được cấu hình qua UI/CLI và kiểm tra lại. Trước lần bật pilot đầu tiên, chạy `seq config list` trên đúng digest đã pin để xác minh tên biến thật và probe health được hỗ trợ; không giả định image có sẵn `curl`/`wget`.
- API key không được commit. Nếu tạm truyền qua `.env.vps`, file phải có quyền `0600`, không in rendered Compose config và phải có quy trình xoay key; đánh giá khả năng chuyển sang secret file trước production.
- Khi rollback, tắt sink ở backend trước; giữ volume Seq cho tới khi xác nhận không cần log cũ.

## 5. Thay đổi backend

Backend hiện đã dùng Serilog, `FromLogContext()` và middleware tạo `CorrelationId`; giữ nguyên Console + File sink trong `Ticketing.Api`.

1. Thêm một phiên bản cố định của `Serilog.Sinks.Seq` tương thích với các package Serilog hiện tại; cập nhật lock/restore và kiểm tra license/CVE của package. Bản triển khai hiện tại dùng `Serilog.Sinks.Seq` **9.2.0**.
2. Code đăng ký sink bằng helper `SeqLoggingConfiguration`, không chèn sink
   vào `WriteTo__1` vì chỉ số này đang dành cho File sink. Biến cấu hình là
   `Seq__ServerUrl`, `Seq__ApiKey` và `Seq__MinimumLevel`; trong
   `production/.env.vps` chúng tương ứng với `SEQ_SERVER_URL`,
   `SEQ_API_KEY` và `SEQ_MINIMUM_LEVEL`. Chỉ đăng ký Seq khi URL có mặt;
   nếu URL có mặt mà API key hoặc cấu hình bắt buộc thiếu/sai, fail cấu hình
   sớm với thông báo không chứa secret.
3. Cấu hình rõ và có giới hạn:
   - URL `http://seq:5341` trong Docker network; URL tuyệt đối HTTP/HTTPS,
     không user-info, query hoặc fragment.
   - API key riêng cho backend.
   - `batchPostingLimit=50`, `period=2s`, `queueSizeLimit=1000`.
   - `eventBodyLimitBytes=256 KiB`.
   - Sink không được block request và không được làm app fail startup khi Seq tạm thời unavailable.
4. Giữ minimum level và override hiện có cho Console/File. Với Seq, đợt pilot
   đầu dùng `Warning` trở lên trong 24 giờ đầu để đo dung lượng/ngày trước
   khi cân nhắc nới xuống `Information`.
5. Rà soát message template, exception, URL và property để loại token, cookie, authorization header, signed URL, password, payment secret và dữ liệu cá nhân không cần thiết.
6. Thêm test cấu hình cho: thiếu URL, URL sai, thiếu key, Seq unavailable lúc startup, Seq unavailable khi runtime, queue đầy và log vẫn đi tới Console/File.

## 6. Storage, retention và backup

- Retention ban đầu: một policy **All events, 7 ngày**, chỉ sau khi đo được dung lượng/ngày. Seq khuyến nghị policy All events vì chi phí xử lý thấp.
- Đặt minimum free storage space theo ngưỡng đã duyệt cho pilot: giữ ít nhất
  **6 GB trống** trên filesystem chứa `seq-data`; Seq phải ngừng ingest trước
  khi làm đầy disk. Không hạ ngưỡng này trong lúc pilot đang chạy.
- Công thức vận hành: `daily_growth × retention_days + index/cleanup margin < disk_free - reserved_free`.
- Theo dõi cả data volume, inode, tốc độ tăng theo ngày và thời gian unindexed tồn đọng.
- Xác định cách backup/restore `seq-data` hoặc export log cần giữ; thực hiện ít nhất một lần restore thử nghiệm trước khi coi Seq là hệ thống vận hành chính thức.

## 7. Thứ tự triển khai

1. Chốt license/user và kết quả Gate 1.
2. Implement sink, redaction và test cấu hình trong CI.
3. Thêm service/volume/network/healthcheck vào Compose; chạy `docker compose ... config -q` với env mẫu không chứa secret thật.
4. Cập nhật deploy test, README ngân sách và runbook secrets/rollback.
5. Merge và build image backend ở CI; pin Seq image bằng digest, kiểm tra architecture và image metadata.
6. Trong maintenance window:
   - Pull Seq và các image release.
   - Khởi động Seq, chờ healthcheck.
   - Khởi tạo admin/API key nếu volume mới.
   - Bật auth ingestion, retention và minimum free storage.
   - Chạy backend với sink tắt trước, xác nhận health.
   - Bật `SEQ_SERVER_URL`/API key và recreate riêng backend.
7. Smoke test:
   - `/health/live` và `/health/ready` bình thường.
   - Gửi một request tạo log có `CorrelationId`; xác nhận event xuất hiện trong Seq.
   - Dừng Seq một lần; xác nhận API vẫn phục vụ và Console/File sink vẫn ghi.
   - Kiểm tra không có secret trong event mẫu.
8. Quan sát 48–72 giờ: RSS/CPU Seq, RAM available host, OOM/restart, disk growth, unindexed backlog và log drop.

## 8. Rollback

1. Tắt `SEQ_SERVER_URL` và API key ở backend, recreate riêng backend bằng release override trước đó.
2. Xác nhận `/health/live`, Console/File log và request API bình thường.
3. Chỉ dừng Seq sau khi xác nhận không cần log đang lưu; không xóa `seq-data` trong rollback thông thường.
4. Nếu rollback do disk/RAM, giảm log level hoặc dừng ingest trước khi xem xét xóa retention data.

## 9. Tiêu chí nghiệm thu

- Compose config hợp lệ; image Seq và backend đều immutable.
- Backend không phụ thuộc availability của Seq để phục vụ request.
- Ingestion được xác thực bằng API key riêng.
- Event tra cứu được theo `CorrelationId`, level và exception.
- Không phát hiện secret trong mẫu log đã kiểm tra.
- Seq dừng không gây downtime API.
- Retention, min-free-space, backup/restore và rollback đã được kiểm thử.
- Số liệu capacity sau pilot đủ để quyết định chạy tiếp trên VPS hay chuyển Seq sang host riêng.
