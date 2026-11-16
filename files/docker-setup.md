# Hướng dẫn Docker — Ticketing Platform

Stack đầy đủ 1 lệnh: **Postgres + RabbitMQ + API (.NET 10) + Frontend (nginx)**.

## Yêu cầu

- Docker Engine 26+ / Docker Desktop (có `docker compose` v2)

## Chạy toàn bộ

```bash
cd production
docker compose up -d --build
```

Lần đầu build mất vài phút (restore NuGet + npm ci). Các lần sau chỉ rebuild layer thay đổi.

| Service | URL | Ghi chú |
|---|---|---|
| Frontend | http://localhost:3000 | nginx SPA + reverse proxy |
| API | http://localhost:5000 | Swagger: `/swagger` |
| Health | `/health/live`, `/health/ready` | ready kiểm tra Postgres |
| SignalR hubs | `/hubs/availability`, `/hubs/notifications` | đi qua nginx websocket proxy |
| RabbitMQ UI | http://localhost:15672 | user/pass `ticketing/ticketing` |
| Postgres | localhost:5432 | `postgres/postgres`, DB `ticketing_dev` |

## Kiến trúc request

```
Browser -> frontend (:3000, nginx)
              |- /            -> static SPA (try_files -> index.html)
              |- /api/        -> backend:8080
              |- /api/inventory/ -> backend:8080 (proxy_buffering off — SSE)
              |- /hubs/       -> backend:8080 (Upgrade headers — SignalR WS)
              |- /auth/       -> backend:8080
              '- /health/     -> backend:8080
```

FE được build với `VITE_API_BASE_URL=""` nên mọi gọi API là same-origin → **không cần CORS**, cookie session hoạt động tự nhiên. Muốn FE gọi API ở domain khác:

```bash
docker compose build frontend --build-arg VITE_API_BASE_URL="https://api.example.com"
```

## Cấu hình backend qua biến môi trường

Compose override appsettings bằng double-underscore (`Section__Key`). Các key chính đã đặt sẵn trong
`production/docker-compose.yml`:

| Biến | Ý nghĩa |
|---|---|
| `ConnectionStrings__Postgres` | trỏ vào service `postgres` |
| `Migrations__ApplyOnStartup` | tự migrate EF khi boot |
| `Cors__AllowedOrigins__0..2` | origins cho CORS policy "Frontend" |
| `RabbitMq__Enabled/HostName/...` | RabbitMQ; broker chưa sẵn sàng thì publisher graceful-disable |
| `Jwt__Authority` | Keycloak realm URL; mặc định `host.docker.internal:8080` (Keycloak trên host) |

Không có Keycloak app vẫn boot; các flow cần JWT sẽ fail khi validate token cho tới khi cấu hình đúng.

## Volumes

- `pgdata` — dữ liệu Postgres
- `rabbitmq-data` — dữ liệu RabbitMQ
- `media-data` — media local storage của API (`/app/App_Data/media`)

Xóa sạch dữ liệu: `docker compose down -v`.

## Build riêng từng image

Context của cả hai Dockerfile là **repo root** (đường dẫn COPY dạng `production/...`):

```bash
# từ repo root
docker build -f production/backend/Dockerfile  -t ticketing-api      .
docker build -f production/frontend/Dockerfile -t ticketing-frontend --build-arg VITE_API_BASE_URL="" .
```

Backend Dockerfile có layered restore (copy csproj trước) — sửa code .cs không phải restore lại NuGet.

## Healthcheck & thứ tự khởi động

`backend` chờ `postgres` + `rabbitmq` healthy rồi mới start; `frontend` chờ `backend`
healthy (curl `/health/live`). Migrations chạy trong quá trình boot API.

## Fix ứng dụng đi kèm (phát hiện khi chạy container DB sạch)

1. **`Program.cs` — `BootstrapPersistenceAsync`:** trước đây chỉ migrate Identity/Notification/Media/Catalog,
   **thiếu Inventory + MapDefinition** → DB mới không có bảng `inventory_units`/`inventory_buckets`
   (snapshot availability trả 500). Đã bổ sung migrate cả hai context.
2. **`CsrfMiddleware`:** miễn `/hubs` khỏi CSRF double-submit — SignalR negotiate/websocket không gửi được
   custom header `X-XSRF-TOKEN`; bảo vệ thực nằm ở `[Authorize]` trên hub + cookie SameSite.
   Trước fix, mọi negotiate bị 400 "Missing CSRF header." (verify: negotiate không auth giờ trả 401 đúng chuẩn).
3. **`package.json` FE:** bổ sung `@tiptap/*` (react, starter-kit, text-style, color, underline, text-align)
   mà `src/createEvent/StepBasicInfo.tsx` đã dùng từ trước nhưng thiếu trong dependencies — `npm ci`
   trong container fail vì thiếu package.

## Đã biết / chưa bao gồm

- **Endpoint nội bộ `/internal/*`** (vd confirm hold): FE nginx trả 404, backend port bind
  `127.0.0.1` trên host — production ingress/gateway **phải** chặn `/internal/*` từ ngoài
  VPC (auth Admin + rate-limit chỉ là lớp trong).
- **Keycloak** không nằm trong compose (dev hiện dùng OIDC ngoài + dev accounts); thêm service
  `keycloak` + realm import nếu muốn all-in-one.
- **MinIO** chưa đưa vào — media dùng local storage; bật sau bằng profile compose nếu cần.
- Log API ghi ra console (Serilog file sink bị override bỏ trong container).
