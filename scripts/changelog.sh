#!/usr/bin/env bash
# Sinh docs/commit-log.md (nhật ký commit chi tiết) từ Conventional Commits bằng git-cliff (N9), cấu hình trong cliff.toml.
# CHANGELOG.md ở gốc repo là release notes viết tay (Keep a Changelog), script này KHÔNG đụng tới.
# git-cliff chạy trong Docker (image ghim tag + digest) — không cần cài gì lên máy host ngoài Docker.
#
#   ./scripts/changelog.sh                  # ghi đè docs/commit-log.md (toàn bộ lịch sử)
#   ./scripts/changelog.sh --check          # chỉ kiểm: thoát 1 nếu docs/commit-log.md chưa khớp lịch sử
#   ./scripts/changelog.sh --tag v1.0.0     # sinh trước khi gắn tag: commit chưa có tag đưa vào mục v1.0.0
#   ./scripts/changelog.sh --unreleased     # in mục "Chưa phát hành" ra stdout (không ghi file)
#
# Mọi tham số khác được chuyển thẳng cho git-cliff (xem `--help`). Kết quả chỉ phụ thuộc lịch sử git và
# cliff.toml (không có ngày giờ chạy trong nội dung) nên chạy lại nhiều lần cho cùng một kết quả.
set -euo pipefail

# Nâng version: đổi cả tag lẫn digest (docker pull orhunp/git-cliff:<tag> rồi
# docker inspect --format '{{index .RepoDigests 0}}' orhunp/git-cliff:<tag>).
GIT_CLIFF_IMAGE="orhunp/git-cliff:2.14.0@sha256:0f72b15def11c5836c9dfb2e4da8b9b52b4bc2c8c2f46c47701b7e68f3998ff7"

REPO_ROOT="$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel)"
OUTPUT="docs/commit-log.md"

# Repo có thể là git worktree: khi đó .git là file trỏ tới thư mục git chung nằm ngoài REPO_ROOT.
# Mount thêm thư mục git chung (chỉ đọc) ở đúng đường dẫn tuyệt đối để git-cliff trong container đọc được.
GIT_COMMON_DIR="$(cd "$REPO_ROOT" && cd "$(git rev-parse --git-common-dir)" && pwd)"
mounts=(-v "$REPO_ROOT:/app")
case "$GIT_COMMON_DIR" in
  "$REPO_ROOT"/*) ;;
  *) mounts+=(-v "$GIT_COMMON_DIR:$GIT_COMMON_DIR:ro") ;;
esac

cliff() {
  # Chạy bằng uid/gid của người dùng hiện tại để file sinh ra không thuộc root.
  docker run --rm \
    --user "$(id -u):$(id -g)" \
    -e HOME=/tmp \
    -e GIT_CONFIG_COUNT=1 -e GIT_CONFIG_KEY_0=safe.directory -e GIT_CONFIG_VALUE_0='*' \
    "${mounts[@]}" -w /app \
    --entrypoint git-cliff \
    "$GIT_CLIFF_IMAGE" --config cliff.toml "$@"
}

if [ "${1:-}" = "--check" ]; then
  shift
  tmp="$(mktemp)"
  trap 'rm -f "$tmp"' EXIT
  cliff "$@" > "$tmp"
  if ! diff -u "$REPO_ROOT/$OUTPUT" "$tmp" > /dev/null 2>&1; then
    echo "docs/commit-log.md chưa khớp lịch sử commit — chạy ./scripts/changelog.sh rồi commit lại." >&2
    diff -u "$REPO_ROOT/$OUTPUT" "$tmp" >&2 || true
    exit 1
  fi
  echo "docs/commit-log.md khớp lịch sử commit."
  exit 0
fi

case "${1:-}" in
  --unreleased) cliff "$@" ;;
  *)
    cliff "$@" --output "$OUTPUT"
    echo "Đã ghi $REPO_ROOT/$OUTPUT"
    ;;
esac
