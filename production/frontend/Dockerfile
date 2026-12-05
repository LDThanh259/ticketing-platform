# syntax=docker/dockerfile:1
# =============================================================================
# Ticketing Platform — Frontend (React + Vite + TS).
# Multi-stage: build bằng Node image, serve static bằng Nginx.
# Build context = REPO ROOT (xem production/docker-compose.yml).
#
#   docker build -f production/frontend/Dockerfile -t ticketing-frontend:local .
# =============================================================================

# ---------------------------------------------------------------------------
# Stage build — npm ci (layer cache) + build
# ---------------------------------------------------------------------------
FROM node:24-alpine AS build
WORKDIR /app

# Chỉ copy package manifests trước để npm ci được cache riêng.
COPY production/frontend/package.json production/frontend/package-lock.json ./
RUN npm ci

COPY production/frontend ./

# Base URL rỗng = gọi same-origin (/api, /hubs, /auth, /health) → Nginx proxy về
# backend, không CORS, SignalR/WebSocket xuyên nginx được.
# Lưu ý: .env local của dev bị loại khỏi context (.dockerignore), nên build-arg
# này là nguồn duy nhất cho VITE_API_BASE_URL khi build image.
# Override khi build: --build-arg VITE_API_BASE_URL="http://api.example.com"
ARG VITE_API_BASE_URL=""
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL

RUN npm run build

# ---------------------------------------------------------------------------
# Stage runtime — Nginx serve static + reverse proxy
# ---------------------------------------------------------------------------
FROM nginx:1.30-alpine AS final
# 1.30 là nhánh STABLE hiện tại (nginx 1.30.8, Alpine 3.24) — 1.29 là mainline,
# không dùng cho production. Base Alpine nhúng sẵn openssl/brotli/c-ares bản cũ:
# 1.27-alpine mang 70 CVE (67 HIGH, 3 CRITICAL), 1.29-alpine còn 58 — trivy gate
# ở CI fail. `apk upgrade` kéo bản vá mới nhất trong repo, đã kiểm về 0 finding.
RUN apk upgrade --no-cache
# Cùng hợp đồng với image .NET: label + env GIT_SHA để CI/deploy xác minh đúng
# commit đang chạy (docker inspect ... .Config.Labels / .Config.Env).
ARG GIT_SHA=unknown
LABEL org.opencontainers.image.revision=$GIT_SHA
ENV GIT_SHA=$GIT_SHA
COPY production/frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
