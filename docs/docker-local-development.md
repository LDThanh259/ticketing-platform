# Docker local development — Ticketing Platform

Tài liệu này mô tả cách chạy **toàn bộ hệ thống** Ticketing Platform trên máy local
bằng Docker Compose. Stack chính (duy nhất cho dev) nằm ở
[`production/docker-compose.yml`](../production/docker-compose.yml).

Redis/RedisInsight, cache khi lỗi, retention opt-in và giới hạn replay được mô tả tại
[runbook Cache/Outbox/RabbitMQ](runbooks/cache-outbox-readiness.md).

## 1. Cấu trúc Docker hiện tại

| File | Vai trò |
| --- | --- |
| `production/docker-compose.yml` | **Stack chính local/development** (postgres + rabbitmq + redis + redisinsight + backend + frontend). |
| `production/backend/Dockerfile` | Image API — SDK `10.0.402` restore/publish → runtime `aspnet:10.0.13` chạy non-root (`USER app`), healthcheck `/health/live`. |
| `production/frontend/Dockerfile` | Image frontend — multi-stage: Node `24-alpine` build (`npm ci` + `npm run build`) → `nginx:1.27-alpine` serve static. |
| `production/frontend/nginx.conf` | Reverse proxy: `/api`, `/auth`, `/hubs` (SignalR/WebSocket), `/api/inventory/` (SSE), `/health` → `backend:8080`; `/internal/*` chặn. |
| `production/.env.example` | Mẫu biến môi trường; copy thành `production/.env` để override. |
| `production/docker-compose.yml` | **Stack duy nhất** cho local, module integration và CI; gồm postgres, rabbitmq, minio, backend và frontend. |
| `infra/docker/docker-compose.keycloak.yml` | Chạy **Keycloak riêng** (optional, kèm realm import `infra/keycloak/realm-export.json`). |
| `infra/docker/docker-compose.spike.yml` | PostgreSQL cho spike booking-concurrency (tham chiếu từ `spikes/`). |

> Ghi chú: các file trong `infra/docker/` phục vụ test/spike/Keycloak độc lập —
> Không chạy thêm compose file nào khác cho mã nguồn module.

## 2. Yêu cầu cài đặt

- **Docker Desktop** (Windows/macOS) hoặc **Docker Engine + Docker Compose v2** (Linux).
- Kiểm tra:
  ```bash
  docker version
  docker compose version
  ```
  Compose cần ≥ v2.17.0 để dùng `up --wait` (`docker compose` — có space, không phải `docker-compose` cũ).
- Các port mặc định (đều bind **loopback `127.0.0.1`**): `5000` (API), `3000` (FE),
  `5433` (Postgres), `5672`/`15672` (RabbitMQ), `5540` (RedisInsight). Redis `6379` chỉ dùng nội bộ Compose. Xem [§8](#8-cách-thay-đổi-port).

## 3. Khởi động hệ thống

Từ **repository root**:

```bash
# Tạo file cấu hình nếu chưa có; điền REDIS_PASSWORD riêng trong .env bị ignore.
#   Windows: copy production\.env.example production\.env
#   Linux/macOS: cp production/.env.example production/.env

docker compose --env-file production/.env -f production/docker-compose.yml up -d --build
```

Stack local tự tạo khóa ký QR trong Docker volume `qr-signing-key`, nên không cần tạo file secret QR trên host.
Redis yêu cầu `REDIS_PASSWORD` từ `.env` hoặc shell environment. Khóa QR vẫn dùng được sau khi restart; `docker compose down -v` sẽ xóa khóa cùng dữ liệu local.

Lần đầu sẽ pull image + restore NuGet + `npm ci` nên có thể mất vài phút.
Chờ đến khi tất cả container healthy:

```bash
docker compose -f production/docker-compose.yml ps
# NAME                IMAGE                  STATUS
# ticketing-api       ticketing-api:local    Up ... (healthy)
# ticketing-frontend  ticketing-frontend:local Up ... 
# ticketing-postgres  postgres:16-alpine     Up ... (healthy)
# ticketing-rabbitmq  rabbitmq:4.3.6-management Up ... (healthy)
```

### Nâng RabbitMQ 3.13 có volume dữ liệu hiện hữu

RabbitMQ không hỗ trợ nâng trực tiếp từ 3.13 lên 4.3. Với volume đang dùng ở 3.13, đi lần lượt qua 4.2 rồi 4.3; giữ volume `rabbitmq-data` trong suốt quá trình. Node name phải khớp node đã tạo volume: trước khi dừng broker, xem `rabbitmq-diagnostics status` và đặt `RABBITMQ_HOSTNAME` cùng `RABBITMQ_NODE_NAME` trong `production/.env` theo giá trị sau `rabbit@`. Giữ hai biến này ổn định khi tái sử dụng volume. Tạo bản sao lưu volume trước khi đổi image. Các lệnh dưới đây giữ image đích trong Compose ở 4.3.6 và chỉ override tạm trong mỗi bước.

```powershell
# Preflight trên broker 3.13 đang chạy: volume đã bật Khepri không thể nâng tại chỗ lên 4.x.
$flags = docker exec ticketing-rabbitmq rabbitmqctl list_feature_flags name state stability
if ($LASTEXITCODE -ne 0) {
  throw 'Could not read RabbitMQ feature flags; stop before upgrading.'
}
$flags
if ($flags -match '(?m)^\s*khepri_db\s+enabled(?:\s|$)') {
  throw 'RabbitMQ 3.13 with Khepri cannot be upgraded in place. Use a blue-green migration to a fresh cluster: https://www.rabbitmq.com/docs/upgrade'
}

# Bật stable feature flags trên 3.13 trước khi đổi image; lệnh all không bật experimental flags.
docker exec ticketing-rabbitmq rabbitmqctl enable_feature_flag all
if ($LASTEXITCODE -ne 0) {
  throw 'Could not enable stable feature flags on RabbitMQ 3.13; stop before upgrading.'
}
# Xác nhận mọi flag có stability=stable đều enabled trước khi tiếp tục.
$flags = docker exec ticketing-rabbitmq rabbitmqctl list_feature_flags name state stability
if ($LASTEXITCODE -ne 0) {
  throw 'Could not verify RabbitMQ feature flags; stop before upgrading.'
}
$flags

# Tạo backup khi broker đã dừng. Thay đường dẫn nếu cần lưu backup ở ổ khác.
$backupDir = Join-Path $env:TEMP 'ticketing-rabbitmq-upgrade'
New-Item -ItemType Directory -Force $backupDir | Out-Null
# Lấy đúng named volume đang mount vào thư mục dữ liệu của broker.
$volumeName = docker inspect --format '{{range .Mounts}}{{if eq .Destination "/var/lib/rabbitmq"}}{{.Name}}{{end}}{{end}}' ticketing-rabbitmq
if ($LASTEXITCODE -ne 0) {
  throw 'Could not inspect the RabbitMQ container; do not back up or upgrade the volume.'
}
$volumeName = ($volumeName -join '').Trim()
if ([string]::IsNullOrWhiteSpace($volumeName)) {
  throw 'Could not determine the RabbitMQ data volume; do not back up or upgrade.'
}
$volumeName
$backupArchive = Join-Path $backupDir 'rabbitmq-before-upgrade.tar.gz'
docker compose -f production/docker-compose.yml stop rabbitmq
if ($LASTEXITCODE -ne 0) {
  throw 'Could not stop RabbitMQ; do not back up or upgrade the volume.'
}
docker run --rm `
  --mount "type=volume,source=$volumeName,target=/data,readonly" `
  --mount "type=bind,source=$($backupDir.Replace('\','/')),target=/backup" `
  alpine:3.20 sh -c 'tar -czf /backup/rabbitmq-before-upgrade.tar.gz -C /data .'
if ($LASTEXITCODE -ne 0) {
  throw 'RabbitMQ volume backup failed; do not change the image.'
}
if (-not (Test-Path -LiteralPath $backupArchive -PathType Leaf)) {
  throw 'RabbitMQ volume backup archive was not created; do not change the image.'
}
if ((Get-Item -LiteralPath $backupArchive).Length -eq 0) {
  throw 'RabbitMQ volume backup archive is empty; do not change the image.'
}

$previousRabbitmqImage = $env:RABBITMQ_IMAGE
try {
  # Bước cầu nối 3.13 -> 4.2; chờ healthcheck pass trước bước tiếp theo.
  $env:RABBITMQ_IMAGE = 'rabbitmq:4.2.9-management'
  docker compose -f production/docker-compose.yml up -d --wait --wait-timeout 180 rabbitmq
  if ($LASTEXITCODE -ne 0) {
    throw 'RabbitMQ 4.2 did not deploy and become healthy; stop before continuing.'
  }
  docker compose -f production/docker-compose.yml ps rabbitmq
  docker exec ticketing-rabbitmq rabbitmq-diagnostics status
  if ($LASTEXITCODE -ne 0) {
    throw 'Could not read RabbitMQ 4.2 node status; stop before continuing.'
  }
  docker exec ticketing-rabbitmq rabbitmqctl enable_feature_flag all
  if ($LASTEXITCODE -ne 0) {
    throw 'Could not enable RabbitMQ 4.2 feature flags; do not upgrade to 4.3.'
  }

  # Bước 4.2 -> 4.3.6; kiểm tra lại version, queue và message count sau khi healthy.
  $env:RABBITMQ_IMAGE = 'rabbitmq:4.3.6-management'
  docker compose -f production/docker-compose.yml up -d --wait --wait-timeout 180 rabbitmq
  if ($LASTEXITCODE -ne 0) {
    throw 'RabbitMQ 4.3 did not deploy and become healthy; stop before continuing.'
  }
  docker compose -f production/docker-compose.yml ps rabbitmq
  $brokerVersion = docker exec ticketing-rabbitmq rabbitmq-diagnostics server_version -q
  if ($LASTEXITCODE -ne 0) {
    throw 'Could not read the running RabbitMQ version; stop before continuing.'
  }
  $brokerVersion = ($brokerVersion -join ' ').Trim()
  $brokerVersion
  if ($brokerVersion -notmatch '^4\.3(?:\.|$)') {
    throw "Expected RabbitMQ 4.3, but the running broker reports '$brokerVersion'; stop before continuing."
  }
  docker exec ticketing-rabbitmq rabbitmqctl enable_feature_flag all
  if ($LASTEXITCODE -ne 0) {
    throw 'Could not enable RabbitMQ 4.3 feature flags.'
  }
  docker exec ticketing-rabbitmq rabbitmqctl list_queues name type messages
  if ($LASTEXITCODE -ne 0) {
    throw 'Could not verify RabbitMQ queues and message counts.'
  }
} finally {
  if ($null -eq $previousRabbitmqImage) {
    Remove-Item Env:\RABBITMQ_IMAGE -ErrorAction SilentlyContinue
  } else {
    $env:RABBITMQ_IMAGE = $previousRabbitmqImage
  }
}
```

Không dùng `docker compose down -v` trong quá trình này: thao tác đó xóa volume cùng định nghĩa queue và message. Nếu image 4.2 không healthy, dừng ở bước đó và khôi phục volume backup trước khi quay lại image 3.13; không thử downgrade trên cùng volume đã mở bằng RabbitMQ 4.x.

Khi backend start lần đầu, nó **tự chạy migration** (`Migrations__ApplyOnStartup=true`):
tất cả EF migration của các module, tạo bảng `outbox_messages`/`inbox_messages`,
seed OpenIddict applications. Không cần chạy migration bằng tay.

Outbox worker xử lý event và publisher `payment.confirmed` được bật mặc định trong Compose.
Ticket issuance chạy ở service riêng `ticket-issuance-worker`; khởi động API và worker:

```bash
docker compose -f production/docker-compose.yml up -d backend ticket-issuance-worker
```

API ghi `payment.confirmed` vào transactional Outbox cùng trạng thái Paid. Outbox publisher gửi
envelope persistent với stable message ID vào `ticketing.ticket-issuance`; worker ACK sau khi vé
và Inbox commit trong cùng PostgreSQL transaction. Queue chính, retry và DLQ là durable.

Queue copy tổng quát `ticketing.payment.events` vẫn tùy chọn và mặc định tắt. Có thể bật các
event refund/late-success copy bằng `OUTBOX_RABBIT_COPY_ENABLED=true` trong `production/.env`;
queue này không phải nguồn phát hành vé.

## 4. Xem log

```bash
# tất cả service
docker compose -f production/docker-compose.yml logs -f

# riêng backend (API) / frontend / postgres / rabbitmq
docker compose -f production/docker-compose.yml logs -f backend
docker compose -f production/docker-compose.yml logs -f frontend
docker compose -f production/docker-compose.yml logs -f postgres
```

Log của backend ra **stdout/stderr** (Serilog console sink).

## 5. Kiểm tra health

```bash
# trạng thái container + healthcheck
docker compose -f production/docker-compose.yml ps

# live — process sống
curl http://localhost:5000/health/live

# ready — kiểm tra kết nối PostgreSQL + cấu hình AuthServer
curl http://localhost:5000/health/ready

# readiness của consumer ticketing (port chỉ mở trong mạng Compose)
docker compose -f production/docker-compose.yml exec ticket-issuance-worker curl -fsS http://127.0.0.1:8081/health/ready
```

`/health/ready` trả `200 {"status":"ready"}` khi DB kết nối được; trả `503` khi chưa.

## 6. Dừng hệ thống

```bash
# dừng container (giữ volume dữ liệu — lần sau up lại vẫn còn dữ liệu)
docker compose -f production/docker-compose.yml down

# dừng + xóa luôn volume (Postgres, RabbitMQ, media) — MẤT DỮ LIỆU
docker compose -f production/docker-compose.yml down -v
```

## 7. URL & credential local

| Service | URL | Credential |
| --- | --- | --- |
| Frontend (Nginx) | <http://localhost:3000> | — |
| API (Swagger) | <http://localhost:5000/swagger> | — |
| API health | <http://localhost:5000/health/live> · <http://localhost:5000/health/ready> | — |
| RabbitMQ Management | <http://localhost:15672> | `ticketing` / `ticketing` |
| PostgreSQL | `localhost:5433` (loopback) | db `ticketing_dev`, user/pass `postgres`/`postgres` |
| Keycloak *(optional, chạy riêng)* | <http://localhost:8080> | admin realm `master`: `admin` / `admin_password`; realm `ticket-dev` |
| MinIO *(không nằm stack mặc định)* | — | xem [§13](#13-keycloak-và-minio-tùy-chọn) |

- Tài khoản app local: đăng ký trực tiếp trên FE (luồng đăng ký/xác nhận email của
  AuthServer nhúng OpenIddict). Bootstrap admin `admin1@example.com` chỉ nằm ở bảng
  users legacy (không có password — dành cho luồng cutover Keycloak).
- User trong realm Keycloak `ticket-dev` (`testuser`, `organizer1`, `admin1`) không
  export kèm password — đặt password qua Admin Console nếu cần dùng.

## 8. Cách thay đổi port

Tạo `production/.env` (copy từ `.env.example`) rồi sửa:

```bash
# production/.env
BACKEND_HOST_PORT=5050        # API ra host
FRONTEND_HOST_PORT=3050       # Frontend ra host
POSTGRES_HOST_PORT=5433       # Postgres ra host
RABBITMQ_HOST_PORT=5672
RABBITMQ_MGMT_PORT=15672
```

Áp dụng:

```bash
docker compose -f production/docker-compose.yml up -d
```

Khi đổi `BACKEND_HOST_PORT`, nhớ cập nhật đồng bộ:

- `AuthServer__Issuer` (mặc định tự tính `http://localhost:{BACKEND_HOST_PORT}/`)
  — issuer token OpenIddict; và
- CORS (`Cors__AllowedOrigins__*`) nếu FE trỏ sang origin khác.

## 9. Cách thay đổi connection string

Cách 1 — đổi từng phần trong `production/.env`:

```bash
POSTGRES_DB=ticketing_dev
POSTGRES_USER=postgres
POSTGRES_PASSWORD=postgres
```

Cách 2 — override toàn bộ connection string backend dùng:

```bash
POSTGRES_CONNECTION_STRING=Host=postgres;Port=5432;Database=my_db;Username=my_user;Password=my_pass;Include Error Detail=true
```

> Trong stack Docker, host Postgres luôn là tên service `postgres`, port nội bộ `5432`
> (port `POSTGRES_HOST_PORT` chỉ là port bind ra host). Backend **không nên** trỏ
> connection string vào `localhost` — hãy dùng tên service.

## 10. Cách chạy riêng backend

Chạy backend trong container (tự kéo theo postgres + rabbitmq do `depends_on`):

```bash
docker compose -f production/docker-compose.yml up -d backend
docker compose -f production/docker-compose.yml logs -f backend
```

Chạy backend bằng `dotnet run` trên host (dùng Postgres container):

```bash
# 1) chỉ chạy infra
docker compose -f production/docker-compose.yml up -d postgres rabbitmq

# 2) (Windows PowerShell)
$env:ASPNETCORE_ENVIRONMENT="Development"
$env:ConnectionStrings__Postgres="Host=localhost;Port=5433;Database=ticketing_dev;Username=postgres;Password=postgres;Include Error Detail=true"
$env:Migrations__ApplyOnStartup="true"
cd production/backend/src/Ticketing.Api
dotnet run
```

Chạy frontend dev (Vite) riêng, trỏ API trong container:

```bash
cd production/frontend
npm ci
# .env local (không commit) đặt VITE_API_BASE_URL=http://localhost:5000
npm run dev        # http://localhost:5173
```

## 11. Cách rebuild image

```bash
# rebuild + recreate tất cả
docker compose -f production/docker-compose.yml up -d --build

# rebuild một service
docker compose -f production/docker-compose.yml build backend
docker compose -f production/docker-compose.yml up -d backend
```

Build tận dụng layer cache: sửa code `.cs` chỉ chạy lại bước publish (restore đã cache);
sửa `package.json` mới chạy lại `npm ci`.

## 12. Cách reset toàn bộ database

```bash
docker compose -f production/docker-compose.yml down -v   # xóa volume dữ liệu
docker compose -f production/docker-compose.yml up -d --build
```

Lần start sau, backend chạy migration trên DB trống như lần đầu. Volume `media-data`
(media local) cũng bị xóa — backup trước nếu cần.

## 13. Keycloak và MinIO (tùy chọn)

**Auth mặc định của local** là AuthServer **OpenIddict nhúng trong backend** — không cần
Keycloak để đăng ký/đăng nhập. Keycloak chỉ cần khi muốn chạy luồng OIDC ngoài
(Keycloak-issued JWT, admin console, user import legacy).

Chạy Keycloak (import realm `ticket-dev` từ `infra/keycloak/realm-export.json`):

```bash
docker compose -f infra/docker/docker-compose.keycloak.yml up -d --build
# Keycloak: http://localhost:8080 — admin/admin_password (realm master)
# Realm đã import: ticket-dev (clients ticketing-spa, ticketing-api)
```

Backend trong compose mặc định đã trỏ `Jwt__Authority` về
`http://host.docker.internal:8080/realms/ticket-dev` (biến `JWT_AUTHORITY`), nên
token Keycloak phát ra được backend xác thực (BearerMode=Dual). Nếu Keycloak chạy
trong cùng network compose, override:

```bash
# production/.env
JWT_AUTHORITY=http://keycloak:8080/realms/ticket-dev
```

**MinIO** chạy trong cùng `production/docker-compose.yml` (endpoint `minio:9000`,
`minioadmin`/`minioadmin`, bucket `ticketing-media`). Đây là cấu hình dùng chung
cho local, module integration và CI; không còn stack integration riêng.

## 14. Chạy test

Backend test — cần .NET SDK `10.0.402`; các suite cần PostgreSQL phải dùng DB test riêng. Chạy bằng PowerShell từ repository root:

```powershell
./scripts/test.ps1
```

Smoke test toàn stack (giống CI) — vẫn dùng compose duy nhất, override port để khớp smoke:

```bash
BACKEND_HOST_PORT=8080 FRONTEND_HOST_PORT=8081 POSTGRES_HOST_PORT=5432 docker compose -f production/docker-compose.yml up -d --build
node scripts/smoke.mjs
docker compose -f production/docker-compose.yml down -v
```

## 15. Lỗi thường gặp và cách xử lý

| Triệu chứng | Nguyên nhân / cách xử lý |
| --- | --- |
| `docker: error during connect ... pipe/docker_engine` | Docker daemon chưa chạy → mở Docker Desktop, chờ `docker info` OK rồi chạy lại. |
| `port is already allocated` | Port bị chiếm → đổi port trong `production/.env` (mặc định Postgres 5433 đã tránh xung đột Postgres local 5432). |
| Backend `restarting` / unhealthy | Migration lỗi hoặc sai credential → xem `docker compose logs backend`; sửa `production/.env`, `down -v` nếu DB hỏng giữa chừng rồi up lại. |
| `/health/ready` trả 503 | DB chưa sẵn sàng hoặc migration đang chạy → đợi vài chục giây, gọi lại; kiểm tra `docker compose ps` (postgres phải healthy). |
| Swagger 404 | Backend phải chạy `ASPNETCORE_ENVIRONMENT=Development` (compose đã set) hoặc `Swagger:Enabled=true`. |
| Log RabbitMQ "Failed to connect ... publisher/consumer disabled" | Tạm thời vô hại — backend không crash; khi broker healthy, publisher kết nối lại được. Kiểm tra `depends_on` đã đợi rabbitmq healthy. |
| Lỗi xác thực token Keycloak (`401`) | Keycloak chưa chạy hoặc sai `JWT_AUTHORITY` → chạy compose Keycloak (§13) hoặc sửa biến. App vẫn boot và vẫn nhận token OpenIddict nội bộ. |
| Upload media lỗi 500/permission | Media local ghi vào `/app/App_Data/media` (volume). Image chạy non-root (`app`) và thư mục đã được chown; nếu tự mount thư mục host khác, đảm bảo quyền ghi cho UID 1654. |
| Frontend build ra URL sai (gọi `localhost:5000`) | `VITE_API_BASE_URL` bị lấy từ `.env` local lọt vào context → kiểm tra không có `production/frontend/.env` trong context (`.dockerignore` đã loại `**/.env`); build với `--build-arg VITE_API_BASE_URL=""`. |
| Build lần đầu rất lâu | Pull image + NuGet restore + `npm ci` — chạy lại lần sau chỉ rebuild layer thay đổi. |
| `docker compose -f ... up` không thấy đổi gì sau sửa code | Cần `--build` (hoặc `docker compose build`) để build lại image trước khi up. |
| Muốn xóa sạch dữ liệu | `docker compose -f production/docker-compose.yml down -v` rồi up lại. |

## 16. Cấu hình production (ngoài phạm vi local)

File compose này **chỉ dành cho local/development** (credential mẫu, không HTTPS).
Production cần: secret injection (không dùng default), HTTPS + trusted forwarded
headers, AuthServer signing certificate + DataProtection keys persisted/dùng chung,
`ASPNETCORE_ENVIRONMENT=Production`, và tách admin network — tham khảo
`docs/archive/operations/deployment.md` và runbook module.

## 17. Metrics và email alerts

Compose gửi metric từ API qua OpenTelemetry Collector sang Prometheus và nạp bốn
rule trong `production/observability/alerts.yml`. Prometheus chuyển cảnh báo tới
Alertmanager trên `http://localhost:9093` (port có thể đổi bằng
`ALERTMANAGER_HOST_PORT`).

`production/observability/alertmanager.yml` là mẫu SMTP: thay relay, địa chỉ gửi
và địa chỉ nhận bằng thông tin môi trường của bạn trước khi dựa vào email alert.
Nếu relay cần xác thực, cấu hình username và password bằng secret file trong môi
trường chạy; không commit mật khẩu. Giá trị `example.com` chỉ để cấu hình mẫu,
không gửi email thật.
