#!/usr/bin/env bash
# Smoke test "1 lệnh" (T6.6): dựng cả hệ thống bằng compose.yaml, chờ 4 service healthy, rồi kiểm qua nginx
# (cùng đường đi với trình duyệt): /health/ready, trang SPA, đăng nhập tài khoản demo admin.
#
#   ./scripts/compose-smoke.sh              # dùng image đã có (CI build sẵn bằng buildx) — compose tự build nếu thiếu
#   ./scripts/compose-smoke.sh --build      # build lại image trước khi chạy (local)
#
# Biến môi trường (mặc định = CI):
#   SMOKE_PROJECT   tên project compose (mặc định minishop). Local nên đặt tên riêng, vd minishop-smoke,
#                   để không đụng dữ liệu dev; khi đó image tên <project>-api / <project>-web.
#   WEB_PORT, COMPOSE_SUBNET   như compose.yaml — đổi khi máy đã chạy stack dev (postgres/redis không mở cổng
#                   host trong compose.yaml nên không cần đổi POSTGRES_PORT/REDIS_PORT).
#   SMOKE_DOWN=1    chạy `docker compose down` (KHÔNG xoá volume) khi xong.
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${SMOKE_PROJECT:-minishop}"
BASE="http://localhost:${WEB_PORT:-8080}"
ADMIN_EMAIL="${SMOKE_ADMIN_EMAIL:-admin@minishop.local}"
ADMIN_PASSWORD="${SEED_ADMIN_PASSWORD:-Admin@123456}"
compose() { docker compose -p "$PROJECT" -f "$REPO_ROOT/compose.yaml" "$@"; }

on_exit() {
  local code=$?
  if [ "$code" -ne 0 ]; then
    echo "::group::Smoke thất bại — trạng thái và log compose"
    compose ps -a || true
    compose logs --no-color --tail=200 || true
    echo "::endgroup::"
  fi
  if [ "${SMOKE_DOWN:-0}" = "1" ]; then compose down || true; fi
  exit "$code"
}
trap on_exit EXIT

start=$(date +%s)
# --wait: chỉ trả về khi mọi service healthy (api chỉ healthy sau migrate + seed); quá hạn → mã lỗi.
compose up -d --wait --wait-timeout 300 "$@"
echo "compose healthy sau $(( $(date +%s) - start ))s"
compose ps

echo "→ GET $BASE/health/ready"
curl -fsS --retry 5 --retry-delay 2 --retry-all-errors "$BASE/health/ready"
echo

echo "→ GET $BASE/ (SPA)"
curl -fsS "$BASE/" | grep -q '<div id="root">' || { echo "index.html không có #root" >&2; exit 1; }

echo "→ POST $BASE/api/v1/auth/login ($ADMIN_EMAIL)"
body=$(curl -fsS -X POST "$BASE/api/v1/auth/login" \
  -H 'Content-Type: application/json' \
  -d "{\"email\":\"$ADMIN_EMAIL\",\"password\":\"$ADMIN_PASSWORD\"}")
echo "$body" | grep -q '"accessToken":"' || { echo "Đăng nhập không trả accessToken: $body" >&2; exit 1; }

echo "→ GET $BASE/api/v1/products (dữ liệu seed)"
curl -fsS "$BASE/api/v1/products?pageSize=1" | grep -q '"items":\[{' || { echo "Không có sản phẩm seed" >&2; exit 1; }

echo "Smoke OK sau $(( $(date +%s) - start ))s"
