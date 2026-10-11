# Docker local development — Ticketing Platform

Tài liệu này mô tả cách chạy **toàn bộ hệ thống** Ticketing Platform trên máy local
bằng Docker Compose. Stack chính (duy nhất cho dev) nằm ở
[`production/docker-compose.yml`](../production/docker-compose.yml).

## 1. Cấu trúc Docker hiện tại

| File | Vai trò |
| --- | --- |
| `production/docker-compose.yml` | **Stack chính local/development** (postgres + rabbitmq + backend + frontend). |
| `production/backend/Dockerfile` | Image API — multi-stage: SDK `9.0` restore/publish → runtime `aspnet:9.0` chạy non-root (`USER app`), healthcheck `/health/live`. |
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
  Compose cần ≥ v2.x (`docker compose` — có space, không phải `docker-compose` cũ).
- Các port mặc định (đều bind **loopback `127.0.0.1`**): `5000` (API), `3000` (FE),
  `5433` (Postgres), `5672`/`15672` (RabbitMQ). Xem [§8](#8-cách-thay-đổi-port).

## 3. Khởi động hệ thống

Từ **repository root**:

```bash
# (tùy chọn) tạo file override — copy mẫu trước
#   Windows: copy production\.env.example production\.env
#   Linux/macOS: cp production/.env.example production/.env

docker compose -f production/docker-compose.yml up -d --build
```

Stack local tự tạo khóa ký QR trong Docker volume `qr-signing-key`, nên không cần file secret trên host
hay phải copy `.env`. Khóa vẫn dùng được sau khi restart; `docker compose down -v` sẽ xóa khóa cùng dữ liệu local.

Lần đầu sẽ pull image + restore NuGet + `npm ci` nên có thể mất vài phút.
Chờ đến khi tất cả container healthy:

```bash
docker compose -f production/docker-compose.yml ps
# NAME                IMAGE                  STATUS
# ticketing-api       ticketing-api:local    Up ... (healthy)
# ticketing-frontend  ticketing-frontend:local Up ... 
# ticketing-postgres  postgres:16-alpine     Up ... (healthy)
# ticketing-rabbitmq  rabbitmq:3.13-management-alpine Up ... (healthy)
```

Khi backend start lần đầu, nó **tự chạy migration** (`Migrations__ApplyOnStartup=true`):
tất cả EF migration của các module, tạo bảng `outbox_messages`/`inbox_messages`,
seed OpenIddict applications. Không cần chạy migration bằng tay.

Outbox worker mặc định tắt. Để opt-in payment event RabbitMQ POC, đặt
`OUTBOX_ENABLED=true` trong `production/.env` rồi khởi động lại backend:

```bash
docker compose -f production/docker-compose.yml up -d backend
```

Worker sao chép `payment.confirmed`, `payment.refunded` và
`payment.late_success_refund_pending` vào queue durable `ticketing.payment.events`.
Queue chỉ nhận bản sao; xử lý Ticketing hiện tại vẫn chạy qua outbox và Inbox.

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

Test backend (unit, không cần Docker) — cần .NET SDK 9 trên host:

```bash
dotnet test production/tests/Ticketing.Api.Tests.csproj -c Release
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
