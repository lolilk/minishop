# Nhật ký commit

Toàn bộ commit của MiniShop, nhóm theo type. File này **được sinh tự động** từ lịch sử commit
(Conventional Commits) bằng [git-cliff](https://git-cliff.org) — đừng sửa tay, hãy chạy `./scripts/changelog.sh`.
Release notes biên tập theo phiên bản nằm ở [CHANGELOG.md](../CHANGELOG.md).

## [Chưa phát hành]

### Tính năng mới

- **frontend:** SPA Vite + React + TypeScript, 11 màn hình, client orval, test Vitest + Playwright (`c543d9d`)
- **backend:** Clean Architecture 4 project, 19 chức năng, Identity + JWT, Redis, EF Core (`71e4f8b`)

### Kiểm thử

- **backend:** unit, integration (Testcontainers) và architecture test (`410480d`)

### Tài liệu

- README, ADR, CHANGELOG (`a848f06`)

### Build và Docker

- Dockerfile nhiều tầng, Docker Compose đủ hệ thống (`ef0cf72`)

### CI

- GitHub Actions, Dependabot, kiểm giấy phép, mẫu PR (`3c478ce`)

### Việc khác

- cấu hình repo, .NET SDK, quy ước code và commit (`04e5151`)

### Khác

- init readme (`365fc50`)
- Initial commit (`4cd3c30`)

