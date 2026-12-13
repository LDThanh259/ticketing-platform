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
# Điền domain, secret, email và PayPal; GIT_SHA khớp source revision của API image.
# VNPay mặc định tắt; nếu bật, dùng credentials live và URL gateway HTTPS production.
# PUBLIC_URL không có dấu / cuối. Không commit production/.env.vps.
```

Cần domain HTTPS, PayPal Client ID/Secret và Webhook ID cùng môi trường, Brevo, mật khẩu mạnh cho
PostgreSQL/Redis/RabbitMQ và `AuthServer:MachineClientSecret`. Giữ các production
startup guard hiện có, MFA bật, Swagger/demo/simulated webhook tắt. Live là mặc định;
để kiểm thử cổng Sandbox ngay trên Production, bật cấu hình bên dưới.

PayPal và VNPay có thể dùng Sandbox trong Production khi bật rõ ràng
`PAYMENT_ALLOW_SANDBOX_IN_PRODUCTION=true` trong env file đang deploy. Đặt
`PAYPAL_BASE_URL=https://api-m.sandbox.paypal.com` và/hoặc
`VNPAY_BASE_URL=https://sandbox.vnpayment.vn/paymentv2/vpcpay.html`; VNPay vẫn cần
`PAYMENT_VNPAY_ENABLED=true`. Client ID/Secret, merchant credentials và PayPal
Webhook ID phải thuộc đúng môi trường Sandbox. Các callback vẫn dùng `PUBLIC_URL`
HTTPS, xác minh webhook/chữ ký vẫn bật; không đổi ASPNETCORE_ENVIRONMENT sang
Development. Cờ này mặc định `false`; trả URL và credentials về Live trước khi tắt.
Sau khi deploy image backend có hỗ trợ cờ, tạo lại riêng service backend bằng đúng
env file và các Compose override của release để nạp cấu hình.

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
Seq pilot là opt-in trong cùng job deploy: đặt **repository variables**
`SEQ_DEPLOY_ENABLED=true` và `SEQ_IMAGE=datalust/seq@sha256:<digest>` để CI
truyền gate và digest xuống `deploy.sh`; để mặc định trống/false thì Seq
không được pull hay khởi động. Admin password hash và API key ingest vẫn chỉ
nằm trong `.env.vps` trên VPS, không đặt trong GitHub và CI không ghi đè file env này.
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

Nếu `/auth/callback` trả `502 Token exchange failed` và log backend có OpenIddict
`ID2083` (`This server only accepts HTTPS requests`), kiểm tra
`AuthServer__InternalIssuer`. Cấu hình VPS phải đặt nó cùng `${PUBLIC_URL}/` như
`AuthServer__Issuer`, thay cho URL HTTP `http://backend:8080/` của development.
BFF dùng URL này cho discovery, đổi code/token, refresh và thu hồi token; request
HTTP trực tiếp bị OpenIddict production từ chối. Giữ yêu cầu HTTPS và xác minh
chứng thư; container cần truy cập được domain HTTPS public qua Caddy/Nginx.
Sau khi cập nhật Compose, tạo lại backend để nạp environment mới và đăng nhập lại
từ `/auth`, không dùng lại URL callback của lần đăng nhập lỗi.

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

## MFA đăng nhập và MFA cho API đặc quyền

Giữ `ASPNETCORE_ENVIRONMENT=Production` và `DEPLOYMENT_TIER=production` trên VPS.
`Identity:Mfa:Enabled` vẫn bắt buộc `true`: tài khoản đã đăng ký 2FA tiếp tục phải
nhập mã khi đăng nhập. Không dùng `IDENTITY_MFA_ENABLED=false` để bỏ yêu cầu MFA
trên VPS; file Compose VPS cố định tính năng này ở trạng thái bật.

Cờ riêng trong `.env.vps` điều khiển yêu cầu bằng chứng MFA của các endpoint có
policy `PrivilegedMfa`:

```dotenv
IDENTITY_MFA_REQUIRE_FOR_PRIVILEGED_ACTIONS=true
```

Mặc định `true`: phiên chỉ có mật khẩu bị từ chối ở API đặc quyền. Đặt `false`
nếu chính sách triển khai cho phép tài khoản chưa đăng ký 2FA thực hiện thao tác
đặc quyền bằng phiên mật khẩu. Cờ này áp dụng cho mọi endpoint gắn policy trên,
bao gồm quản trị identity, vận hành tài chính và provisioning; không chỉ trang
vai trò. Xác thực, role/permission, phạm vi tổ chức và CSRF vẫn được kiểm tra.
MFA đăng nhập của tài khoản đã bật 2FA không bị bỏ qua. Backend ghi cảnh báo rõ
khi khởi động với yêu cầu MFA đặc quyền được tắt.

`GET /api/v1/session` trả `privilegedMfaRequired` theo chính sách hiệu lực và
`isMfa` theo bằng chứng thật của phiên. FE dùng hai trường này; không có cờ build
`VITE_*` để tự quyết định chính sách. Việc bật 2FA không nâng cấp phiên đang mở:
lưu mã khôi phục rồi đăng xuất/đăng nhập lại bằng mã xác thực.

Cần release backend hỗ trợ cờ mới trước khi đổi cấu hình. Sau đó, chỉ đổi giá trị
trong `.env.vps` là thay đổi runtime: tạo lại backend với cùng image digest và
component SHA đang chạy, không build image và không chạy migration. `restart`
container đơn thuần không nạp lại biến môi trường từ Compose. Không chuyển sang
Development để bỏ MFA vì điều đó còn thay đổi certificate và các production guard.

## Khi nào cần build image

Thay đổi Git và thay đổi nội dung image là hai việc khác nhau. Bộ chọn image dùng
fingerprint của đầu vào runtime theo từng thành phần, không chỉ tên thư mục thay
đổi giữa hai commit. Image không đổi được tái sử dụng bằng digest bất biến.

| Thay đổi | Xử lý image |
| --- | --- |
| Tài liệu, báo cáo, test | Không build lại image runtime; vẫn chạy kiểm tra liên quan. |
| Compose, script deploy, cấu hình runtime `.env.vps` | Kiểm tra cấu hình/deploy; giữ image digest, tạo lại service khi cấu hình thay đổi. |
| Mã/asset/dependency FE được đóng gói | Build frontend. |
| Mã/config/dependency API | Build API và các thành phần thực sự tham chiếu phần mã đó. |
| Mã worker | Build worker; không tự động build API nếu API không phụ thuộc worker. |
| Thư viện backend dùng chung | Build từng thành phần có project-reference phụ thuộc thư viện đó. |
| Dockerfile hoặc đầu vào QR key-init | Build image key-init tương ứng. |
| Làm mới base image hoặc bản vá hệ điều hành không đổi source | Chủ động force rebuild qua workflow; fingerprint source không phát hiện thay đổi upstream. |

Release/config SHA là commit triển khai; component SHA là revision đã thực sự
build ra image đó. Khi chỉ đổi cấu hình hoặc chỉ đổi FE, các image được tái sử
dụng phải giữ component SHA gốc, không gán nhãn lại thành SHA release mới.
Smoke-check đối chiếu digest và component SHA riêng của từng service, đồng thời
ghi nhận commit release. Cache chưa có hoặc thiếu metadata hợp lệ không được coi
là image có thể tái sử dụng an toàn.

Chạy `python scripts/runtime-images.py fingerprints` để xem các đầu vào và
fingerprint hiện tại mà không build hoặc truy cập registry. CI lưu
`runtime-images.json` trong artifact `runtime-images-<release SHA>`; manifest chứa
digest, source revision và fingerprint riêng của API, worker, frontend và key-init.
Các image mới được chuyển từ job integration sang publish để image đã smoke-test
cũng chính là image được scan/publish, thay vì build lại trên runner khác.

Lần đầu dùng cơ chế này cần build những thành phần chưa có cache fingerprint;
các lần sau chỉ build thành phần đổi đầu vào. Khi cần cập nhật base image/OS dù
source không đổi, chạy workflow **CI → Run workflow → rebuild_images=true**.
Lựa chọn này làm mới base và bỏ build-layer cache. PR từ fork build local để kiểm
tra mà không yêu cầu quyền đọc registry hoặc phát hành image.

Deploy lưu file không chứa credential ở `releases/<release SHA>-images.yml` trên
VPS để giữ đúng digest và SHA cho các lần thao tác Compose sau. Khi chạy lại
Compose thủ công, dùng cả override release tương ứng; không thay `GIT_SHA` của
image cũ bằng SHA của một commit chỉ thay tài liệu/cấu hình.
