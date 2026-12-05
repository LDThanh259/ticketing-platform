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
# PUBLIC_URL không có dấu / cuối. Không commit production/.env.vps.
```

Cần domain HTTPS, cặp thông tin PayPal live và webhook, Brevo, mật khẩu mạnh cho
PostgreSQL/Redis/RabbitMQ và `AuthServer:MachineClientSecret`. Giữ các production
startup guard hiện có, MFA bật, Swagger/demo/simulated webhook tắt. Nếu chỉ nghiệm
thu PayPal sandbox, dùng cấu hình staging được kiểm thử riêng; không bỏ production
guard để chạy sandbox với tên môi trường Production.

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

CI hiện tại trên main publish ba image runtime; image QR init cần được build và
chuyển riêng theo bước dưới. Job deploy hiện có chỉ dùng `docker-compose.yml`, chưa
áp dụng hai override VPS/DB ngoài. Quy trình trong thư mục này là lựa chọn deploy
riêng; merge cấu hình không tự chuyển server đang chạy sang cấu hình VPS mới.

```bash
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml build
```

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
  run --rm backend --migrate
docker compose --env-file production/.env.vps -p ticketing-vps \
  -f production/docker-compose.yml -f production/docker-compose.vps.yml up -d --no-build
```

`run --rm backend --migrate` chờ các dependency và init hoàn thành trước khi chạy
migration. Không dùng `--wait` với các init container một lần vì chúng thoát 0 khi
hoàn thành. API `--migrate` sử dụng migration path của ứng dụng và production guard;
không thay bằng sửa SQL thủ công. QR init chỉ tạo khóa khi volume chưa có khóa.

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
