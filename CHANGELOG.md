# Changelog

Mọi thay đổi đáng chú ý của MiniShop được ghi ở đây.
Định dạng theo [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/), đánh số phiên bản theo [Semantic Versioning 2.0.0](https://semver.org/spec/v2.0.0.html).
File này viết tay. Nhật ký toàn bộ commit được sinh tự động ở [docs/commit-log.md](docs/commit-log.md) (git-cliff, N9).

## [Unreleased]

### Added

- **Thanh tiến trình trạng thái đơn** ở chi tiết đơn (khách và admin): tick xanh cho bước đã qua, dấu hiệu riêng cho bước hiện tại, xám cho bước chưa tới; đơn huỷ có bước "Đã huỷ" màu đỏ.
- **SEO cơ bản:** `robots.txt` (chặn `/api/`), meta description trong `index.html`, nginx gắn `X-Robots-Tag: noindex, nofollow` cho trang riêng tư (giỏ, đặt hàng, đơn, admin, đăng nhập/đăng ký). README "Ghi chú SEO" liệt kê việc đã làm và việc để dành cho Next.js.

## [1.0.0] - 2026-11-26

Bản nộp bài đầu tiên. Website bán hàng mini thanh toán COD, chạy bằng một lệnh `docker compose up --build -d`. Stack gồm .NET 10 (Clean Architecture 4 project, Minimal API), React 19 (Vite, TypeScript strict), PostgreSQL 17 và Redis 7.2. Cách chạy, tài khoản demo và sơ đồ có trong [README.md](README.md).

### Added — 19 chức năng bắt buộc

- **Khách vãng lai (F1–F7):** danh sách sản phẩm có phân trang, lọc theo danh mục và tìm theo tên (`ILIKE` + index GIN `pg_trgm`, ADR 0004); chi tiết sản phẩm; đăng ký; đăng nhập; đăng xuất.
- **Khách hàng (F8–F13):** giỏ hàng lưu ở Redis, có TTL; đặt hàng `POST /api/v1/orders` qua 4 tầng, trả mã đơn; lịch sử đơn và chi tiết đơn; huỷ đơn khi đơn còn "Mới".
- **Admin (F14–F19):** khu `/admin` chỉ dành cho role Admin; CRUD danh mục; CRUD sản phẩm, có upload ảnh và ẩn/hiện; danh sách đơn có lọc, chi tiết đơn; chuyển trạng thái `Mới → Đã xác nhận → Hoàn thành` hoặc `Mới → Đã huỷ`. Chuyển sai luồng trả **409**.
- **11 màn hình React:** 8 màn phía khách, 3 màn admin.

### Added — 3 quy tắc nghiệp vụ

- **R1 Giá chốt lúc đặt:** tên và giá được chụp vào `order_items`. Đổi giá sau khi đặt thì đơn vẫn giữ giá cũ (có test).
- **R2 Chỉ xem và huỷ đơn của mình, chỉ khi đơn còn "Mới":** đơn của người khác trả 404 (không lộ là đơn có tồn tại), sai trạng thái trả 409.
- **R3 Sản phẩm ẩn không hiện và không đặt được:** sản phẩm bị ẩn sau khi đã nằm trong giỏ thì đặt hàng trả 409 `order.product_unavailable`.

### Added — Kiến trúc và kỹ thuật bắt buộc

- Backend: 4 project Domain / Application / Infrastructure / Api, có Central Package Management và `TreatWarningsAsErrors`. DDD với aggregate `Order`, value object `Money`, `Email`, `ShippingInfo` và state machine. CQRS qua `Mediator` (source generator, MIT; ADR 0002) thay cho MediatR. FluentValidation; ProblemDetails (RFC 9457) có `code` ổn định.
- Xác thực: ASP.NET Core Identity; JWT access token 15 phút chỉ giữ trong memory; refresh token xoay vòng, lưu dạng hash, đặt trong cookie `HttpOnly; Secure; SameSite=Strict`. Có hai policy Admin và Customer.
- Dữ liệu: EF Core 10 + Npgsql; soft delete; audit interceptor; tự migrate và seed khi khởi động (idempotent). HybridCache (L1 + Redis) cho sản phẩm, invalidate theo tag.
- Vận hành: Serilog JSON có correlation id; health check `/health`, `/health/ready` (PostgreSQL + Redis), `/health/live`. Upload ảnh kiểm magic bytes, tối đa 2 MB, lưu trong volume.
- Frontend: React Router (guard + lazy route); TanStack Query; Zustand; client sinh bằng orval từ OpenAPI; interceptor refresh single-flight; React Hook Form + Zod, map lỗi server vào đúng field; Tailwind + shadcn/ui; có trạng thái skeleton/empty/toast và Error Boundary.

### Added — Nâng cao

- **N1** Rate limit đăng nhập và đăng ký theo IP thật của client sau nginx (ForwardedHeaders chỉ tin mạng compose).
- **N2** Domain event `OrderPlaced`, dispatch sau khi `SaveChanges` commit thành công.
- **N3** Phát hiện dùng lại refresh token: thu hồi cả family.
- **N6** Optimistic update giỏ hàng có rollback; prefetch chi tiết sản phẩm khi hover.
- **N7** Đồng bộ đăng xuất giữa các tab (BroadcastChannel + Web Locks).
- **N8** Cập nhật trạng thái đơn theo thời gian thực bằng SignalR: hub `/api/v1/hubs/orders` đẩy event `OrderStatusChanged` tới đúng khách, SPA hiện toast. WebSocket đi qua nginx; access log không ghi query string (kể cả query của Referer) và error log của location hub chỉ ở mức `crit`, để JWT `?access_token=` không lọt vào log.
- **N4 / T6.7** E2E Playwright (`@playwright/test` 1.65.1, Chromium) trên stack compose thật: đăng ký → đăng nhập → thêm giỏ → đặt hàng → admin xác nhận → khách nhận toast realtime và vẫn thấy trạng thái mới sau khi tải lại. Có job `e2e` trong CI.
- **N5 (phần Seq)** Seq tuỳ chọn sau compose profile `observability` (UI chỉ bind 127.0.0.1); API chỉ gửi log khi có `Seq__ServerUrl`. Seq không phải OSS: bản Individual miễn phí cho cá nhân/dev theo EULA. Chưa có OpenTelemetry tracing.
- **N9** Trivy quét image (chặn lỗi HIGH/CRITICAL đã có bản vá); báo cáo và chính sách giấy phép NuGet + npm trong CI; nhật ký commit sinh bằng git-cliff chạy trong Docker (`./scripts/changelog.sh`).
- **N11** Đăng nhập bằng Google, chỉ cho Customer: `GET /api/v1/auth/google`, OAuth2 authorization code flow với state, correlation cookie và PKCE. Email của Admin bị từ chối; email chưa xác minh không được gắn vào tài khoản có sẵn. Mặc định **tắt**: bật bằng `GOOGLE_CLIENT_ID`/`GOOGLE_CLIENT_SECRET` trong `.env` (xem README, guide §53).
- **N10** Output caching cho GET catalog công khai, xoá theo tag khi admin ghi; thống kê đơn theo ngày cho admin (`GET /api/v1/admin/orders/stats/daily`, một câu `GROUP BY` theo múi giờ shop, ADR 0005) và trang `/admin/stats` vẽ biểu đồ bằng SVG thuần (cột số đơn + đường doanh thu, dùng được bằng bàn phím, có bảng số liệu); dark mode Sáng/Tối/Theo hệ thống không nháy; i18n Tiếng Việt/English không dùng thư viện.
- Khác: pipeline behavior Logging + Validation (mọi command có validator, trừ 3 ngoại lệ ghi lý do, có architecture test giữ); projection bằng Mapperly; optimistic concurrency bằng `xmin` (trả 409); architecture test bằng NetArchTest; Lighthouse 100/100/96 qua nginx.

### Added — Hạ tầng, CI, tài liệu

- Dockerfile nhiều tầng cho cả api và web. Image ghim version: `dotnet/sdk:10.0.404` → `dotnet/aspnet:10.0.15`; `node:22.23.5-alpine` → `nginx-unprivileged:1.31.7-alpine`. Container chạy user non-root (api `app` uid 1654, web `nginx` uid 101).
- `compose.yaml` gồm 4 service, đều có healthcheck và `depends_on: condition: service_healthy`. Image ghim `postgres:17.12-alpine` và `redis:7.2.17-alpine` (bản cuối giấy phép BSD). Chỉ `web` có cổng host, mặc định bind `127.0.0.1:8080`. nginx phục vụ SPA và proxy `/api`, `/uploads`, `/health` cùng origin. Mọi biến đều có giá trị mặc định cho demo, liệt kê đủ trong `.env.example`.
- GitHub Actions có 5 job `backend`, `frontend`, `images`, `licenses`, `e2e`: build, kiểm format, lint, typecheck, test, `npm audit --omit=dev`, ngân sách bundle, compose smoke, gateway test, Trivy, báo cáo giấy phép. Action ghim theo SHA, `permissions: contents: read`.
- Dependabot (nuget, npm, github-actions, docker); mẫu PR có mục "Đã kiểm tra gì"; Conventional Commits.
- Tài liệu: README có sơ đồ kiến trúc và sequence PlaceOrder; ADR 0001–0005.

### Security

- Không có secret thật trong repo. Giá trị mặc định có chữ `DEV-ONLY`/`change-me`; ngoài Development, API log cảnh báo khi vẫn dùng khoá JWT hoặc mật khẩu admin mẫu.
- Header bảo mật ở nginx: CSP, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`.
- Lượt kiểm cuối (25/11/2026): `npm audit --omit=dev` cho 0 lỗ hổng. Báo cáo giấy phép gồm 911 package: allowed 907, exception 4 (đã ghim version và sha256), denied 0, unreviewed 0.

### Kiểm chứng của bản phát hành

| Bộ | Kết quả |
|---|---|
| Backend: unit + integration (Testcontainers) + architecture | 855/855 |
| Frontend: Vitest + Testing Library + MSW; typecheck + lint | 454/454; sạch, tải đầu 180,8 KB gzip (ngân sách 200 KB) |
| Gateway nginx trên stack compose thật | 28/28 (stack `minishop-t72m`, 26/11) |
| Chính sách giấy phép | 19/19 |
| E2E Playwright trên stack compose | 1/1 (chạy 3 lượt xanh) |
| Clone mới của commit `c95490a`, project compose riêng | Healthy sau 27 s khi build có cache. Build `--no-cache` 61 s, cộng 17 s tới healthy. Đăng nhập admin và customer được, có dữ liệu seed |

### Known issues — giới hạn đã biết

- Thời gian "≤ 15 phút trên máy sạch thật" và việc CI xanh trên GitHub chưa được người dùng kiểm.
- N11 chưa thử với Google thật; mới kiểm bằng handler Google giả và nhánh "chưa cấu hình". Tài khoản tạo qua Google không có mật khẩu.
- N8 đã chạy trọn luồng trên Chromium qua E2E; chưa thử tay Safari/Firefox. Job `e2e` chưa từng chạy trên GitHub runner.
- Không có HTTPS: cookie `Secure` làm phiên không refresh được khi truy cập qua IP LAN.
- Key Data Protection nằm trong container (không có volume): api restart giữa chuỗi đăng nhập Google thì lần đó báo `google_failed`.
- Ảnh của sản phẩm đã xoá mềm chưa được dọn khỏi volume.
- Từng gặp test backend chập chờn nhưng chưa tái hiện được.
- Chưa làm: OpenTelemetry tracing (package chưa duyệt), xác nhận email/reset mật khẩu, MinIO, .NET Aspire.

Danh sách đầy đủ ở mục "Giới hạn đã biết" của README.

---

[Unreleased]: https://github.com/lolilk/minishop/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/lolilk/minishop/releases/tag/v1.0.0
