#!/usr/bin/env bash
# Xuất snapshot OpenAPI của backend vào frontend/openapi/v1.json để `npm run gen:api` chạy offline/CI.
#
# Backend chỉ map /openapi/v1.json ở Development, nên script chạy API trong container .NET 10 SDK
# (cùng image với scripts/dotnet.sh — host KHÔNG cần .NET), tắt migrate/seed (không cần DB),
# lấy JSON qua cổng loopback rồi dừng container.
#
# Dùng (từ frontend/):  npm run openapi:export
# Biến tuỳ chọn:
#   OPENAPI_SOURCE_ROOT  thư mục chứa backend/ + global.json (mặc định: gốc repo). Đặt sang bản
#                        `git archive HEAD` khi muốn xuất từ code đã commit, không lẫn code đang sửa.
#   OPENAPI_PORT         cổng loopback trên host (mặc định 5099).
set -euo pipefail

SDK_IMAGE="${SDK_IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0.404}"
FRONTEND_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REPO_ROOT="$(cd "$FRONTEND_DIR/.." && pwd)"
SOURCE_ROOT="${OPENAPI_SOURCE_ROOT:-$REPO_ROOT}"
PORT="${OPENAPI_PORT:-5099}"
OUT="$FRONTEND_DIR/openapi/v1.json"
NAME="minishop-openapi-export-$$"

docker run -d --rm --name "$NAME" \
  -v "$SOURCE_ROOT":/repo -w /repo \
  -v minishop-nuget:/root/.nuget/packages \
  -p "127.0.0.1:$PORT:8080" \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
  -e ASPNETCORE_ENVIRONMENT=Development \
  -e ASPNETCORE_URLS=http://+:8080 \
  -e Database__MigrateOnStartup=false \
  "$SDK_IMAGE" dotnet run --project backend/src/MiniShop.Api --no-launch-profile >/dev/null
trap 'docker stop "$NAME" >/dev/null 2>&1 || true' EXIT

TMP="$(mktemp)"
for _ in $(seq 1 150); do
  if curl -fsS "http://127.0.0.1:$PORT/openapi/v1.json" -o "$TMP" 2>/dev/null; then
    mkdir -p "$(dirname "$OUT")"
    # Bỏ `servers` (chứa cổng tạm của lần xuất) để snapshot ổn định giữa các lần chạy.
    node -e 'const fs=require("fs");const d=JSON.parse(fs.readFileSync(process.argv[1],"utf8"));delete d.servers;fs.writeFileSync(process.argv[2],JSON.stringify(d,null,2)+"\n");' "$TMP" "$OUT"
    rm -f "$TMP"
    (cd "$FRONTEND_DIR" && npx --no-install prettier --write openapi/v1.json >/dev/null)
    echo "Đã ghi $OUT"
    exit 0
  fi
  if ! docker inspect "$NAME" >/dev/null 2>&1; then
    echo "Container API đã dừng trước khi trả OpenAPI." >&2
    exit 1
  fi
  sleep 2
done
echo "Hết thời gian chờ /openapi/v1.json" >&2
docker logs "$NAME" 2>&1 | tail -40 >&2
exit 1
