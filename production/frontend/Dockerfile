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
FROM nginx:1.27-alpine AS final
COPY production/frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
