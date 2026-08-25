# syntax=docker/dockerfile:1
# Build context = REPO ROOT (xem production/docker-compose.yml)
# vì đường dẫn COPY tính từ gốc repo.

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Layer 1: chỉ copy csproj (giữ nguyên cấu trúc thư mục để ProjectReference resolve)
# -> dotnet restore được cache, không chạy lại khi chỉ sửa code .cs
COPY production/backend/src/Modules/Ticketing.Admission/*.csproj ./production/backend/src/Modules/Ticketing.Admission/
COPY production/backend/src/Modules/Ticketing.Booking/*.csproj ./production/backend/src/Modules/Ticketing.Booking/
COPY production/backend/src/Modules/Ticketing.Catalog/*.csproj ./production/backend/src/Modules/Ticketing.Catalog/
COPY production/backend/src/Modules/Ticketing.Identity/*.csproj ./production/backend/src/Modules/Ticketing.Identity/
COPY production/backend/src/Modules/Ticketing.Inventory/*.csproj ./production/backend/src/Modules/Ticketing.Inventory/
COPY production/backend/src/Modules/Ticketing.MapDefinition/*.csproj ./production/backend/src/Modules/Ticketing.MapDefinition/
COPY production/backend/src/Modules/Ticketing.Media/*.csproj ./production/backend/src/Modules/Ticketing.Media/
COPY production/backend/src/Modules/Ticketing.Notification/*.csproj ./production/backend/src/Modules/Ticketing.Notification/
COPY production/backend/src/Modules/Ticketing.Payment/*.csproj ./production/backend/src/Modules/Ticketing.Payment/
COPY production/backend/src/Modules/Ticketing.Ticketing/*.csproj ./production/backend/src/Modules/Ticketing.Ticketing/
COPY production/backend/src/Ticketing.Api/*.csproj ./production/backend/src/Ticketing.Api/
COPY production/backend/src/Ticketing.Core/*.csproj ./production/backend/src/Ticketing.Core/
COPY production/backend/src/Ticketing.Infrastructure/*.csproj ./production/backend/src/Ticketing.Infrastructure/
RUN dotnet restore production/backend/src/Ticketing.Api/Ticketing.Api.csproj

# Layer 2: toàn bộ source + publish
COPY production/backend/ ./production/backend/
RUN dotnet publish production/backend/src/Ticketing.Api/Ticketing.Api.csproj \
    --configuration Release --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app

# curl cho docker-compose healthcheck (/health/live)
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Bind mọi interface trong container (mặc định Kestrel chỉ bind localhost)
ENV ASPNETCORE_URLS=http://+:8080
# Log ra console thay vì file trong container
ENV Serilog__WriteTo__0__Name=Console

EXPOSE 8080
ENTRYPOINT ["dotnet", "Ticketing.Api.dll"]
