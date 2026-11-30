# MiniShop API — image nhiều tầng: SDK (restore + publish) → ASP.NET runtime (non-root).
#
# Build context là GỐC REPO (cần .editorconfig + global.json ở gốc: build bật
# EnforceCodeStyleInBuild + TreatWarningsAsErrors, thiếu .editorconfig thì luật khác đi):
#   docker build -f backend/Dockerfile -t minishop-api:local .
# File loại trừ: backend/Dockerfile.dockerignore (BuildKit ưu tiên file này hơn .dockerignore ở gốc).
#
# Version image ghim khớp scripts/dotnet.sh (SDK 10.0.404 → runtime 10.0.15).

# ── Tầng 1: build ───────────────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
WORKDIR /src

# Chỉ copy file khai báo trước → layer restore được cache, đổi code .cs không phải tải lại package.
COPY global.json .editorconfig ./
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/
COPY backend/src/MiniShop.Domain/MiniShop.Domain.csproj backend/src/MiniShop.Domain/
COPY backend/src/MiniShop.Application/MiniShop.Application.csproj backend/src/MiniShop.Application/
COPY backend/src/MiniShop.Infrastructure/MiniShop.Infrastructure.csproj backend/src/MiniShop.Infrastructure/
COPY backend/src/MiniShop.Api/MiniShop.Api.csproj backend/src/MiniShop.Api/
RUN --mount=type=cache,id=minishop-nuget,target=/root/.nuget/packages \
    dotnet restore backend/src/MiniShop.Api/MiniShop.Api.csproj

# Mã nguồn (bin/obj/uploads/tests đã bị loại ở Dockerfile.dockerignore).
COPY backend/src/ backend/src/
RUN --mount=type=cache,id=minishop-nuget,target=/root/.nuget/packages \
    dotnet publish backend/src/MiniShop.Api/MiniShop.Api.csproj \
      -c Release -o /app/publish --no-restore -p:UseAppHost=false

# ── Tầng 2: runtime ─────────────────────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15 AS final
WORKDIR /app

# Kestrel nghe HTTP 8080 trong mạng nội bộ compose; TLS (nếu có) do proxy phía trước lo.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080

COPY --from=build /app/publish .

# Ảnh upload: FileStorage:RootPath mặc định "uploads" (tương đối WORKDIR) → /app/uploads.
# Tạo sẵn và trao quyền cho user app để volume mới mount vào (rỗng) kế thừa owner này.
RUN mkdir -p /app/uploads && chown -R "$APP_UID:$APP_UID" /app/uploads
VOLUME ["/app/uploads"]

# User non-root có sẵn trong image .NET 8+ (APP_UID=1654).
USER $APP_UID

# Image aspnet không có curl/wget → dùng /dev/tcp của bash gọi /health/live (liveness, không đụng DB).
# start-period dài vì API migrate + seed trước khi mở cổng.
HEALTHCHECK --interval=10s --timeout=3s --start-period=60s --retries=5 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/live HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "MiniShop.Api.dll"]
