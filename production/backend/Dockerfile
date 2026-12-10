# syntax=docker/dockerfile:1
# =============================================================================
# Ticketing Platform API — production-ready multi-stage build.
#
# Build context = REPO ROOT (xem production/docker-compose.yml và
# scripts/rehearse-rollback.ps1 — cả hai đều gọi build từ gốc repo).
#
#   docker build -f production/backend/Dockerfile -t ticketing-api:local .
#
# Runtime cấu hình 100% qua environment variables (ConnectionStrings__Postgres,
# Jwt__Authority, RabbitMq__*, Media__*, Migrations__ApplyOnStartup...), không có
# secret nào được hard-code trong image.
# =============================================================================

# ---------------------------------------------------------------------------
# Stage SDK: restore (layer cache) + publish
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0.405 AS build
WORKDIR /src

# Layer 1 — chỉ copy các file *.csproj, giữ nguyên cây thư mục để
# ProjectReference resolve; dotnet restore được cache, không chạy lại
# khi chỉ sửa code .cs.
COPY production/backend/src/Ticketing.Api/*.csproj            ./production/backend/src/Ticketing.Api/
COPY production/backend/src/Ticketing.Core/*.csproj           ./production/backend/src/Ticketing.Core/
COPY production/backend/src/Ticketing.Infrastructure/*.csproj ./production/backend/src/Ticketing.Infrastructure/
COPY production/backend/src/Modules/Ticketing.Admission/*.csproj     ./production/backend/src/Modules/Ticketing.Admission/
COPY production/backend/src/Modules/Ticketing.Booking/*.csproj       ./production/backend/src/Modules/Ticketing.Booking/
COPY production/backend/src/Modules/Ticketing.Catalog/*.csproj       ./production/backend/src/Modules/Ticketing.Catalog/
COPY production/backend/src/Modules/Ticketing.Identity/*.csproj      ./production/backend/src/Modules/Ticketing.Identity/
COPY production/backend/src/Modules/Ticketing.Inventory/*.csproj     ./production/backend/src/Modules/Ticketing.Inventory/
COPY production/backend/src/Modules/Ticketing.MapDefinition/*.csproj ./production/backend/src/Modules/Ticketing.MapDefinition/
COPY production/backend/src/Modules/Ticketing.Media/*.csproj         ./production/backend/src/Modules/Ticketing.Media/
COPY production/backend/src/Modules/Ticketing.Notification/*.csproj  ./production/backend/src/Modules/Ticketing.Notification/
COPY production/backend/src/Modules/Ticketing.Payment/*.csproj       ./production/backend/src/Modules/Ticketing.Payment/
COPY production/backend/src/Modules/Ticketing.Ticketing/*.csproj     ./production/backend/src/Modules/Ticketing.Ticketing/
COPY production/backend/src/Ticketing.TicketIssuance.Worker/*.csproj ./production/backend/src/Ticketing.TicketIssuance.Worker/

RUN dotnet restore production/backend/src/Ticketing.Api/Ticketing.Api.csproj
RUN dotnet restore production/backend/src/Ticketing.TicketIssuance.Worker/Ticketing.TicketIssuance.Worker.csproj

# Layer 2 — toàn bộ source (chỉ cây src/; tests/tools không nằm trong image)
# rồi publish. --no-restore để tái dùng restore ở layer trên.
COPY production/backend/src ./production/backend/src

RUN dotnet publish production/backend/src/Ticketing.Api/Ticketing.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish/api \
    /p:UseAppHost=false

RUN dotnet publish production/backend/src/Ticketing.TicketIssuance.Worker/Ticketing.TicketIssuance.Worker.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish/ticket-issuance \
    /p:UseAppHost=false

# SkiaSharp (thumbnail) chỉ ship native lib cho RID linux-x64 khi publish portable —
# các RID khác (win-x64, osx, linux-arm, musl, ...) là ~470MB và không bao giờ chạy
# trong image này. Phải prune ở ĐÂY (build stage) chứ không phải sau COPY: xoá ở
# runtime stage vẫn giữ bytes trong layer trước đó. win-x64 chỉ cần cho dev/CI Windows.
RUN for app in api ticket-issuance; do \
        if [ -d "/app/publish/$app/runtimes" ]; then \
            find "/app/publish/$app/runtimes" -mindepth 1 -maxdepth 1 -type d ! -name linux-x64 -exec rm -rf {} +; \
        fi; \
    done

# ---------------------------------------------------------------------------
# Stage runtime — image ASP.NET nhỏ nhất phù hợp (net10.0), chạy non-root
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS api-runtime
WORKDIR /app
ARG GIT_SHA=unknown
LABEL org.opencontainers.image.revision=$GIT_SHA
ENV GIT_SHA=$GIT_SHA

# curl cho HEALTHCHECK (image aspnet không kèm sẵn curl).
# --only-upgrade apt/libapt-pkg6.0t64: bản 2.8.3 của base noble mang
# CVE-2026-109518 (HIGH) và trivy gate ở CI fail khi còn. Chỉ nâng đúng hai gói
# này, không `upgrade` toàn bộ, để ffmpeg (pin 7:6.1.1-3ubuntu5) không bị kéo
# sang phiên bản khác.
RUN apt-get update \
    && apt-get install -y --no-install-recommends --only-upgrade apt libapt-pkg6.0t64 \
    && apt-get install -y --no-install-recommends curl ffmpeg=7:6.1.1-3ubuntu5 \
    && ffmpeg -version | head -n 1 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish/api .

# Non-root: user 'app' (UID 1654) có sẵn trong aspnet image.
# Tạo trước logs/ + App_Data/media rồi chown để Serilog file sink và Media
# (local storage) ghi được; bản thân named volume của compose cũng copy-up
# ownership này khi mount lần đầu.
RUN mkdir -p /app/logs /app/App_Data/media \
    && chown -R app:app /app

USER app

# Bind mọi interface trong container (Kestrel mặc định chỉ bind localhost)
ENV ASPNETCORE_URLS=http://+:8080

EXPOSE 8080

# Healthcheck endpoint thực tế: GET /health/live (luôn trả 200 khi process sống).
# Liveness thuần (không phụ thuộc DB) — đúng vai trò healthcheck của container.
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "Ticketing.Api.dll"]

# The worker image is an explicit target; keep it before the API's default target.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS ticket-issuance-worker
WORKDIR /app
ARG GIT_SHA=unknown
LABEL org.opencontainers.image.revision=$GIT_SHA
ENV GIT_SHA=$GIT_SHA

# Cùng lý do vá apt như stage api-runtime (CVE-2026-109518).
RUN apt-get update \
    && apt-get install -y --no-install-recommends --only-upgrade apt libapt-pkg6.0t64 \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish/ticket-issuance .
USER app
ENV ASPNETCORE_URLS=http://+:8081
EXPOSE 8081
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=6 \
    CMD curl -fsS http://127.0.0.1:8081/health/ready || exit 1
ENTRYPOINT ["dotnet", "Ticketing.TicketIssuance.Worker.dll"]

# The API is the default target for plain `docker build` and compose services
# that do not set an explicit target.
FROM api-runtime AS final
