# Tầng 1 — build: có SDK đầy đủ. Copy csproj trước rồi restore: đổi code không phải tải lại package (cache layer).
FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
WORKDIR /src
COPY global.json .editorconfig ./
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/MiniShop.Domain/MiniShop.Domain.csproj backend/src/MiniShop.Domain/
COPY backend/src/MiniShop.Application/MiniShop.Application.csproj backend/src/MiniShop.Application/
COPY backend/src/MiniShop.Infrastructure/MiniShop.Infrastructure.csproj backend/src/MiniShop.Infrastructure/
COPY backend/src/MiniShop.Api/MiniShop.Api.csproj backend/src/MiniShop.Api/
RUN dotnet restore backend/src/MiniShop.Api/MiniShop.Api.csproj
COPY backend/src/ backend/src/
RUN dotnet publish backend/src/MiniShop.Api/MiniShop.Api.csproj -c Release -o /app/publish --no-restore -p:UseAppHost=false

# Tầng 2 — chạy: chỉ có runtime, không có SDK và mã nguồn; chạy bằng user thường (không phải root)
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
RUN mkdir -p /app/uploads && chown -R "$APP_UID:$APP_UID" /app/uploads
USER $APP_UID
ENTRYPOINT ["dotnet", "MiniShop.Api.dll"]
