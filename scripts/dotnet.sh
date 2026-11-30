#!/usr/bin/env bash
# Chạy lệnh `dotnet` bên trong container .NET 10 SDK — máy host KHÔNG cần cài .NET.
# Dùng:  ./scripts/dotnet.sh build backend/MiniShop.slnx
#        cd backend && ../scripts/dotnet.sh test
set -euo pipefail

SDK_IMAGE="${SDK_IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0.404}"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# Giữ nguyên thư mục hiện tại (tính tương đối so với gốc repo) khi vào container.
case "$PWD" in
  "$REPO_ROOT"*) REL="${PWD#"$REPO_ROOT"}" ;;
  *) echo "Hãy chạy script từ bên trong repo MiniShop." >&2; exit 1 ;;
esac

TTY_ARGS=()
# Chỉ cấp quyền điều khiển Docker (docker.sock) khi chạy test (Testcontainers) hoặc khi
# đặt MINISHOP_DOCKER=1. build/restore/format không cần quyền này (giảm rủi ro chuỗi cung ứng).
DOCKER_ARGS=()
if [ "${1:-}" = "test" ] || [ "${MINISHOP_DOCKER:-0}" = "1" ]; then
  DOCKER_ARGS=(-v /var/run/docker.sock:/var/run/docker.sock)
fi
if [ -t 0 ] && [ -t 1 ]; then TTY_ARGS=(-it); fi

exec docker run --rm ${TTY_ARGS[@]+"${TTY_ARGS[@]}"} \
  -v "$REPO_ROOT":/repo \
  -w "/repo$REL" \
  -v minishop-nuget:/root/.nuget/packages \
  -v minishop-dotnet-tools:/root/.dotnet/tools \
  -v minishop-dotnet-toolcache:/root/.dotnet/toolResolverCache \
  ${DOCKER_ARGS[@]+"${DOCKER_ARGS[@]}"} \
  --add-host=host.docker.internal:host-gateway \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e DOTNET_NOLOGO=1 \
  -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  -e ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}" \
  "$SDK_IMAGE" dotnet "$@"
