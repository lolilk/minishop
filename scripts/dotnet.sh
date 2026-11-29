#!/usr/bin/env bash
# Chạy `dotnet` trong container .NET 10 SDK
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REL="${PWD#"$ROOT"}"
if [ "$REL" = "$PWD" ]; then echo "Hãy chạy từ bên trong thư mục dự án: $ROOT" >&2; exit 1; fi
exec docker run --rm -i \
  -v "$ROOT":/repo -w "/repo$REL" \
  -v minishop60-nuget:/root/.nuget/packages \
  -v minishop60-dotnet:/root/.dotnet \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
  mcr.microsoft.com/dotnet/sdk:10.0.404 dotnet "$@"
