# Deploy trên VPS 2 vCPU và RAM 4 GiB

Cấu hình này dành cho một VPS chạy một replica API. Sáu service thường trực là
PostgreSQL, RabbitMQ, Redis, API, worker phát hành vé và frontend Nginx. Giữ nguyên
outbox/inbox, webhook, đối soát thanh toán, xử lý hold hết hạn và thu hồi/phát hành
vé. Tự động refund PayPal đến muộn vẫn tắt trừ khi được bật rõ ràng trong env.

Không chạy RedisInsight, MinIO, OTEL Collector, Prometheus hay Alertmanager.
RabbitMQ không bật plugin management, Prometheus hoặc shovel; không publish cổng
database, Redis, broker hay API. Chỉ frontend có cổng loopback để host proxy HTTPS.
Ba container init chỉ chuẩn bị quyền volume/khóa QR rồi thoát.

Nếu đã có PostgreSQL trên Azure hoặc server riêng, dùng thêm override và quy trình
trong [Kết nối PostgreSQL bên ngoài](external-postgres.md). Khi đó PostgreSQL local
không được khởi chạy; các bước dùng hai file Compose dưới đây dành cho DB local.

## Ngân sách tài nguyên

| Service | RAM tối đa | Giới hạn CPU mỗi container |
| --- | ---: | ---: |
| API | 1024 MiB | 1.25 |
| PostgreSQL | 1024 MiB | 1.0 |
| RabbitMQ | 512 MiB | 0.5 |
| Worker phát hành vé | 384 MiB | 0.5 |
| Redis | 160 MiB, cache tối đa 96 MiB | 0.25 |
| Frontend | 96 MiB | 0.25 |
| Tổng RAM tối đa thường trực | 3200 MiB | Chia sẻ 2 vCPU của VPS |

Giới hạn RAM là trần bảo vệ, không phải số RAM thực dùng hoặc bảo đảm sức tải.
Khoảng 896 MiB còn lại dành cho OS, Docker, HTTPS proxy và bộ nhớ đệm. CPU là giới
hạn burst riêng; các container vẫn tranh hai vCPU thật, không được cấp CPU riêng.
Cần đo tải trên VPS trước khi công bố số người dùng đồng thời. Không build .NET
và frontend trên VPS lúc đang phục vụ: build ở CI/máy phát triển, chuyển image sang
VPS rồi chạy `--no-build`.

API/worker dùng workstation GC và trần managed heap 70% RAM container; phần còn
lại dành cho native memory, thread, connection và ffmpeg. Worker phát hành vé chạy
concurrency 1, prefetch 4. Video vẫn được hỗ trợ nhưng ffmpeg giới hạn một thread
codec/filter; video dài vẫn có thể chiếm CPU và nên chuyển sang máy riêng khi tải
tăng. Ảnh giới hạn decode 12 megapixel/8 MiB. Log Docker xoay 10 MiB × 3 file;
Serilog file cũng được chặn kích thước và số file giữ lại.

## Dữ liệu media

Deploy mới dùng `LocalStorageProvider` đã có, lưu file trong volume `media-data`.
Backup cả PostgreSQL lẫn volume media và giữ nguyên khóa Data Protection, chứng
thư OpenIddict, khóa QR qua các lần thay container. Không chạy `down -v` với dữ liệu
cần giữ. Đây không phải storage nhiều replica và không tự sao chép sang máy khác.

**Nếu chuyển dữ liệu đang dùng MinIO:** chưa được đổi provider ngay. Phải copy đủ
object/variant vào đúng storage key trên volume Local và chuyển metadata provider
một cách có kiểm tra, hoặc tiếp tục chạy storage hiện có tới khi di chuyển xong.
Override này không tự di chuyển dữ liệu MinIO và không sửa stack local đang chạy.

## Chuẩn bị release

Chạy các lệnh dưới đây từ repo root trên Linux. Yêu cầu Docker Compose >= 2.24.4.
Luôn dùng cả hai file Compose và cùng project name/env file cho mọi lệnh.

```bash
cp production/.env.vps.example production/.env.vps
# Điền domain, secret, email và PayPal; GIT_SHA là git rev-parse HEAD của release.
# VNPay mặc định tắt; nếu bật, dùng credentials live và URL gateway HTTPS production.
# PUBLIC_URL không có dấu / cuối. Không commit production/.env.vps.
```

Cần domain HTTPS, PayPal live Client ID/Secret và Webhook ID, Brevo, mật khẩu mạnh cho
PostgreSQL/Redis/RabbitMQ và `AuthServer:MachineClientSecret`. Giữ các production
startup guard hiện có, MFA bật, Swagger/demo/simulated webhook tắt. Nếu chỉ nghiệm
thu PayPal sandbox, dùng cấu hình staging được kiểm thử riêng; không bỏ production
guard để chạy sandbox với tên môi trường Production.

### Phân biệt hai mẫu env

`production/.env.example` dành cho Compose local; `production/.env.vps.example`
dành cho VPS và không cần có cùng toàn bộ biến. Không ghép `.env` local vào file
VPS. Compose không tự chuyển mọi biến trong env file vào container: chỉ biến được
khai báo trong `environment`, `image`, `volumes` hoặc build args mới có tác dụng.
Luôn truyền `--env-file production/.env.vps` khi chạy lệnh trên VPS.

| Nhóm | Cách cấu hình VPS |
| --- | --- |
| DB ngoài | Điền `POSTGRES_HOST`, `POSTGRES_PORT`, DB/user/password và thêm override external-db; xem `external-postgres.md`. |
| Domain/auth/payment callback | Chỉ đặt `PUBLIC_URL`; override suy ra issuer, CORS, BFF return allowlist, PayPal return/cancel và VNPay return/IPN. Biến URL local không ghi đè các giá trị này. |
| Bảo mật/chế độ chạy | Override cố định MFA, HTTPS metadata, outbox và booking rate limit bật; Swagger, demo, simulated webhook, startup migration/backfill và OTLP tắt. Không cần sao chép các cờ local. |
| VNPay | `PAYMENT_VNPAY_ENABLED=false` mặc định. Điền TMN/HashSecret và gateway live trước khi bật `true`; chỉ điền credentials không tự bật provider. |
| QR | Khóa nằm trong volume `qr-signing-key`; biến cũ `TICKETING_QR_PRIVATEKEYPEM` không được Compose đọc. `NotBefore` phải là ngày ISO hợp lệ; `NotAfter` để trống với khóa Active không hết hạn. `TICKETING_QR_EXPIRY_BUFFER=1.00:00:00` là 24 giờ; giá trị cũ `24:00:00` được .NET hiểu là 24 ngày nên cần sửa nếu env đang dùng. |
| RabbitMQ | Giữ `RABBITMQ_HOSTNAME`/`RABBITMQ_NODE_NAME` khớp nhau và đúng node identity đã dùng với volume; không đổi tên theo ID container mới. |
| Media/giám sát | VPS cố định Local storage; MinIO và bộ giám sát không khởi chạy mặc định. Không cần các biến MinIO/port dashboard của local. |
| Notification client | `NOTIFICATION_SERVICE_CLIENT_SECRET` tùy chọn, chỉ dành cho dịch vụ gửi thông báo riêng; Brevo API key vẫn bắt buộc ở production. |

Các ô bắt buộc phải điền gồm `GIT_SHA`, DB/Redis/RabbitMQ password, machine client
secret, PFX/password, Brevo key/sender, PayPal live credentials/Webhook ID và email
admin thật. Các tag image cũng phải tồn tại trên VPS hoặc registry của bạn. Mẫu có
giá trị ví dụ không có nghĩa là đã sẵn sàng chạy production. Không in toàn bộ
`docker compose config` khi dùng env thật vì nó chứa secret; dùng `config -q`.

Tạo chứng thư OpenIddict một lần bằng OpenSSL trên máy quản trị, bảo quản PFX và
mật khẩu. Thư mục bind phải tồn tại và user UID 1654 trong container phải đọc được
PFX; không dùng chmod world-readable cho khóa riêng.

```bash
mkdir -p production/secrets/auth-server
openssl req -x509 -newkey rsa:3072 -sha256 -days 365 -nodes \
  -subj '/CN=Ticketing OpenIddict' -keyout /tmp/ticketing-auth.key \
  -out /tmp/ticketing-auth.crt
openssl pkcs12 -export -inkey /tmp/ticketing-auth.key -in /tmp/ticketing-auth.crt \
  -out production/secrets/auth-server/openiddict-signing.pfx
# Nhập cùng mật khẩu AUTH_SERVER_SIGNING_CERTIFICATE_PASSWORD trong env.
sudo chown 1654:1654 production/secrets/auth-server/openiddict-signing.pfx
chmod 600 production/secrets/auth-server/openiddict-signing.pfx
rm /tmp/ticketing-auth.key /tmp/ticketing-auth.crt
```

Build image trên máy build, dùng env của release. Đặt API_IMAGE,
TICKET_ISSUANCE_WORKER_IMAGE, FRONTEND_IMAGE và QR_KEY_INIT_IMAGE theo cùng release;
chuyển ba image runtime và image init QR nhỏ tới VPS bằng registry hoặc docker
save/load. Các secret env là runtime, không đưa vào build arg/image.

CI trên main/master build, scan và publish cả ba image runtime lẫn QR init theo
cùng commit. Job production dùng đủ ba file Compose, tức cấu hình VPS với DB ngoài;
quy trình hai file bên dưới vẫn dành cho deploy thủ công với PostgreSQL local.

```bash
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml build
```

### Deploy CI với PostgreSQL external

Đặt repository variable `DEPLOY_PRODUCTION=true`. GitHub environment `production`
cần variables `VPS_HOST`, `VPS_USER`, `VPS_DEPLOY_PATH`, `GHCR_USERNAME`;
secrets `VPS_SSH_PRIVATE_KEY`, `VPS_SSH_KNOWN_HOSTS`, `GHCR_PULL_TOKEN`.
Token pull cần quyền đọc cả bốn package
`backend`, `ticket-issuance-worker`, `frontend`, `qr-key-init`. VPS user phải dùng
Docker không cần sudo. Không cần Telegram token cho cấu hình VPS này.

Chuẩn bị sẵn `$VPS_DEPLOY_PATH/production/.env.vps` với DB ngoài và production
secrets, cùng PFX ở thư mục cấu hình bởi
`AUTH_SERVER_SIGNING_CERTIFICATE_DIRECTORY`. CI chỉ copy ba file Compose runtime,
override maintenance, script và hai file cấu hình Nginx/RabbitMQ; không ghi đè env,
PFX hay Caddy trên server.
Thiếu env/PFX hoặc cấu hình sai thì job thất bại, không quay về env local.

`vps/deploy.sh` dùng project name **`ticketing-platform`** để giữ nguyên volume của
deployment hiện có. Khi chuyển từ project khác, phải đối chiếu volume khóa/media/
broker trước, không đổi project name tùy tiện. Script dùng khóa `flock`, chạy bằng
file đã upload với stdin đóng; mọi Compose run/exec đều tắt interactive stdin.

Script pull image trước, dừng API/worker cũ, backup **database external** bằng client
PostgreSQL 16 với TLS `verify-full`, kiểm tra archive rồi mới migrate và khởi động
ứng dụng. Có khoảng downtime trong bước backup/migrate. Backup được tạo với quyền
`600` trong `$VPS_DEPLOY_PATH/backups`; file `.partial` được giữ nếu backup lỗi.
Lỗi không tự khởi động lại binary cũ sau thay đổi schema. Khóa QR và các volume
được giữ qua release, không dùng `down -v` hay tự xóa PostgreSQL local cũ.

Job chỉ báo `Production smoke passed` sau khi xác minh digest/SHA của ba runtime
container, health API/worker và `/health/version`, `/health/live`, `/health/ready`,
SPA qua cổng loopback Nginx. Kiểm tra này không đi qua Caddy; chỉ đổi Caddy từ trang
HTTPS tạm sang reverse proxy khi ứng dụng đã sẵn sàng, rồi kiểm tra lại HTTPS public.

## Khởi động và migration

Kiểm tra config mà không in secret (`config -q`). Backup trước mỗi release và chỉ
chạy một migration runner. Migration bắt buộc chạy trước API, vì auto-migrate và
backfill lúc startup được tắt trong cấu hình VPS.

```bash
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml config -q
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml \
  up -d --no-build --wait --wait-timeout 180 postgres redis rabbitmq
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml \
  -f production/docker-compose.vps.maintenance.yml \
  run --rm backend --migrate
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml up -d --no-build
```

`run --rm backend --migrate` chờ các dependency và init hoàn thành trước khi chạy
migration. Không dùng `--wait` với các init container một lần vì chúng thoát 0 khi
hoàn thành. API `--migrate` sử dụng migration path của ứng dụng và production guard;
không thay bằng sửa SQL thủ công. QR init chỉ tạo khóa khi volume chưa có khóa.

Override `docker-compose.vps.maintenance.yml` chỉ dành cho container backend tạm
(kiểm tra PFX và `--migrate`). Nó bỏ IP tĩnh khỏi container tạm để tránh trùng
`172.31.253.3` của API đang chạy. Không thêm override này vào `up` và không bật
`--use-aliases` khi chạy container tạm; runtime tiếp tục giữ IP và DNS của API.

`--migrate` cũng tạo/cập nhật các client OpenIddict theo cấu hình và tạo các scope
còn thiếu, bao gồm `ticketing-bff` và `ticketing-api`. Callback của browser client
được suy ra từ `PUBLIC_URL` (`https://<domain>/auth/callback`). Chạy lại không tạo
client trùng. API vẫn giữ `Migrations__ApplyOnStartup=false`; bước migration riêng
phải hoàn thành trước khi API bắt đầu phục vụ request.

### Kiểm tra lỗi client đăng nhập

Nếu `/connect/authorize` báo `The specified 'client_id' is invalid` với
`ticketing-bff`, database có thể chưa được seed client. Các image cũ chỉ migrate
schema khi chạy `--migrate`: cần build/deploy backend chứa bản sửa seed, rồi chạy
quy trình backup/migrate của release mới. Chạy lại image cũ không bổ sung client.
Với deployment CI đang có, giữ project `ticketing-platform` và đủ ba file Compose
như trong `deploy.sh`.

Sau deploy, chạy lệnh dưới với domain đã đặt trong `PUBLIC_URL`. Yêu cầu không có
cookie này phải trả `302` tới trang `/auth`, xác nhận client, callback, scope và
proxy `/connect/` hợp lệ. Không thêm `-L`, vì cần xem phản hồi của endpoint authorize.

```bash
public_url=https://tickets.example.com
curl --silent --show-error --fail-with-body \
  --dump-header - --output /dev/null --get \
  "$public_url/connect/authorize" \
  --data-urlencode 'client_id=ticketing-bff' \
  --data-urlencode "redirect_uri=$public_url/auth/callback" \
  --data-urlencode 'response_type=code' \
  --data-urlencode 'scope=openid profile email offline_access ticketing-api' \
  --data-urlencode 'state=deployment-smoke' \
  --data-urlencode 'code_challenge=0123456789012345678901234567890123456789012' \
  --data-urlencode 'code_challenge_method=S256'
```

Đây là kiểm tra đăng ký client trước đăng nhập; vẫn cần kiểm thử đăng nhập/MFA thực
tế. Nếu nhận `200` kèm HTML SPA, kiểm tra image/cấu hình Nginx đã chuyển tiếp
`/connect/` và `/.well-known/` tới backend.

## HTTPS và kiểm tra

Cài Caddy trên host, sửa domain trong `Caddyfile.example` rồi dùng làm cấu hình
reverse proxy. Nó chuyển HTTPS public về `127.0.0.1:3000`. Nginx VPS chỉ tin gateway
`172.31.253.1` của network dành riêng để đọc IP/proto do host proxy chuyển tiếp;
API chỉ tin Nginx tại `172.31.253.2`. Nếu subnet xung đột, cập nhật đồng thời subnet,
hai IP container, KnownProxies và set_real_ip_from trong nginx.conf.

```bash
curl -fsS https://tickets.example.com/health/live
curl -fsS https://tickets.example.com/health/ready
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml ps
docker stats --no-stream
```

Kiểm thử đăng nhập/MFA, upload ảnh, giữ/hủy/hết hạn ghế, thanh toán, nhận vé, QR và
check-in trước khi phục vụ người dùng. Giữ healthcheck và log cục bộ dù không có bộ
giám sát. Theo dõi RAM/CPU, OOMKilled, queue phát hành vé và dung lượng đĩa; đừng chỉ
đọc tổng RAM lúc idle. Cần nâng máy hoặc tách worker nếu thường xuyên chạm giới hạn.

Rollback cấu hình tài nguyên/proxy bằng file Compose đã kiểm thử với cùng release
ứng dụng và volume. Việc đổi về binary cũ cần đánh giá tương thích dữ liệu riêng:
sau refactor show-map, allocation mới có thể không có `MapVersionId`, nên bảng/cột
legacy còn tồn tại không bảo đảm binary cũ đọc/ghi được. Không mặc định dùng image
trước refactor để rollback. Diễn tập backup/restore trước cutover và ưu tiên sửa
tiếp bằng release tương thích sau khi đã mở ghi. Xem [ADR map show](../../docs/adr/2026-11-29-show-owned-maps.md).
Không dùng các lệnh khởi động stack local không có override trên VPS vì sẽ kéo thêm
service giám sát.
