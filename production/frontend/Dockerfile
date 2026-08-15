# syntax=docker/dockerfile:1
FROM node:24-alpine AS build
WORKDIR /app

COPY production/frontend/package.json production/frontend/package-lock.json ./
RUN npm ci

COPY production/frontend ./
RUN npm run build

FROM nginx:1.27-alpine AS final
COPY production/frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 80

