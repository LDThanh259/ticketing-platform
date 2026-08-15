# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY production/backend/Ticketing.Api.csproj ./production/backend/
RUN dotnet restore production/backend/Ticketing.Api.csproj

COPY production/backend ./production/backend
RUN dotnet publish production/backend/Ticketing.Api.csproj --configuration Release --output /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "Ticketing.Api.dll"]

