# Đóng góp cho MiniShop

## Quy trình nhánh

1. Không commit thẳng vào `main` (đã bật branch protection).
2. Tạo nhánh tính năng từ `main` mới nhất:
   ```bash
   git switch main && git pull
   git switch -c feat/catalog-list
   ```
   Tiền tố nhánh: `feat/`, `fix/`, `chore/`, `docs/`, `test/`, `refactor/`, `ci/`.
3. Commit theo Conventional Commits (bên dưới), push nhánh và mở Pull Request vào `main`.
4. Điền đủ mẫu PR, đặc biệt mục **"Đã kiểm tra gì"**.
5. PR chỉ được merge khi CI xanh (job `backend` và `frontend`).

## Conventional Commits

Định dạng: `<type>(<scope>): <mô tả ngắn, thể mệnh lệnh>`

| type | Dùng khi |
|---|---|
| `feat` | Thêm chức năng |
| `fix` | Sửa lỗi |
| `test` | Thêm/sửa test |
| `refactor` | Đổi cấu trúc code, không đổi hành vi |
| `docs` | Tài liệu, ADR |
| `ci` | Workflow CI |
| `build` | Docker, compose, package |
| `chore` | Việc lặt vặt khác |

Ví dụ:

```text
feat(orders): place order from cart
fix(auth): rotate refresh token atomically
test(domain): cover order state machine
docs(adr): choose minimal api
ci: add trivy scan
```

Đổi contract API (breaking change): thêm `!` sau type/scope, ví dụ `feat(api)!: rename product slug field`, hoặc thêm dòng `BREAKING CHANGE: ...` ở footer.

## CHANGELOG và nhật ký commit

Có hai file, mỗi file một mục đích:

- **`CHANGELOG.md`** (gốc repo): release notes **viết tay** theo [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), mỗi phiên bản một mục, viết cho người đọc (người chấm, người dùng). Sửa tay trong cùng PR với thay đổi, ghi vào mục `[Unreleased]`.
- **`docs/commit-log.md`**: nhật ký **toàn bộ commit**, sinh tự động bằng [git-cliff](https://git-cliff.org) (cấu hình `cliff.toml`, nhóm theo type ở bảng trên). Không sửa tay file này. git-cliff chạy trong Docker (image ghim tag + digest trong script), không cần cài gì thêm:

```bash
./scripts/changelog.sh                # sinh lại docs/commit-log.md (mục "Chưa phát hành" khi chưa có tag)
./scripts/changelog.sh --check        # thoát 1 nếu docs/commit-log.md chưa khớp lịch sử commit
./scripts/changelog.sh --tag v1.0.0   # trước khi gắn tag: đưa các commit chưa phát hành vào mục 1.0.0
```

- Commit sinh lại nhật ký dùng `docs(changelog): ...`. Type/scope này được bỏ qua khi sinh, nên `--check` vẫn xanh ngay sau khi commit.
- Commit nâng version của Dependabot (`chore(deps)`, `build(deps)`, `chore(deps-dev)`) và commit merge cũng bị bỏ qua.
- Chỉ dòng tiêu đề commit được đưa vào nhật ký. Thân commit và footer (ví dụ `Co-Authored-By:`) không xuất hiện.
- Hash commit rút gọn có trong nhật ký, nên rebase hoặc squash-merge sẽ làm `--check` đỏ: sinh lại sau khi merge.
- Quy trình phát hành: chuyển `[Unreleased]` của `CHANGELOG.md` thành `[X.Y.Z] - ngày` → `./scripts/changelog.sh --tag vX.Y.Z` → commit `docs(changelog): release vX.Y.Z` → `git tag vX.Y.Z`.
