# syntax=docker/dockerfile:1
# Build context = REPO ROOT (xem production/docker-compose.yml)

FROM node:24-alpine AS build
WORKDIR /app

COPY production/frontend/package.json production/frontend/package-lock.json ./
RUN npm ci

COPY production/frontend ./

# Base URL rỗng = gọi same-origin (/api, /hubs, /auth) -> nginx proxy về backend,
# không CORS, SignalR websocket đi xuyên nginx được.
# Override khi build: --build-arg VITE_API_BASE_URL="http://api.example.com"
ARG VITE_API_BASE_URL=""
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL

RUN npm run build

FROM nginx:1.27-alpine AS final
COPY production/frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80
