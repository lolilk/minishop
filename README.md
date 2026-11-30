# MiniShop

Website bán hàng mini (COD): khách xem/tìm sản phẩm, giỏ hàng, đặt hàng, xem và huỷ đơn; admin quản lý danh mục, sản phẩm (ảnh, ẩn/hiện) và xử lý đơn.
Stack: .NET 10 (Clean Architecture, Minimal API) + React 19 (Vite, TypeScript strict) + PostgreSQL 17 + Redis 7.2, chạy bằng Docker Compose.

## Kiến trúc

```mermaid
flowchart LR
  B["Trình duyệt"] -->|"http://localhost:8080"| W["web: nginx + SPA React<br/>(frontend/nginx/default.conf)"]
  W -->|"/api/, /uploads/, /health → http://api:8080<br/>(cùng origin)"| API["MiniShop.Api<br/>Minimal API /api/v1"]
  subgraph BE["backend/src (container api)"]
    API --> APP["MiniShop.Application<br/>Command/Query + Mediator"]
    API --> INF["MiniShop.Infrastructure<br/>EF Core, Identity, Redis, file"]
    INF --> APP
    APP --> DOM["MiniShop.Domain<br/>Order, Product, Money…"]
  end
  INF --> PG[("PostgreSQL<br/>volume pgdata")]
  INF --> R[("Redis<br/>giỏ hàng, khoá checkout,<br/>HybridCache L2")]
  INF --> U[("volume uploads<br/>/app/uploads")]
```

Mũi tên trong khung backend là chiều tham chiếu project (Dependency Rule, có architecture test bằng NetArchTest). Domain không tham chiếu project nào. Chỉ `web` có cổng host; API, Postgres và Redis nằm trong mạng compose.

### Luồng đặt hàng (PlaceOrder) qua 4 tầng

```mermaid
sequenceDiagram
  autonumber
  actor K as Khách
  participant SPA as SPA: CheckoutPage (usePlaceOrder)
  participant API as Api: OrderEndpoints.PlaceOrderAsync
  participant M as Mediator: LoggingBehavior → ValidationBehavior
  participant H as Application: PlaceOrderCommandHandler
  participant D as Domain: Order / OrderLine / ShippingInfo
  participant I as Infrastructure: RedisCartStore, ProductRepository, OrderRepository, UnitOfWork
  participant DB as Redis + PostgreSQL

  K->>SPA: Nhập tên, SĐT, địa chỉ → "Xác nhận đặt hàng"
  SPA->>API: POST /api/v1/orders (Bearer JWT, qua nginx)
  Note over API: Policy CustomerOnly (401/403)
  API->>M: sender.Send(PlaceOrderCommand)
  M->>M: PlaceOrderCommandValidator (lỗi → 400 theo field)
  M->>H: Handle(command)
  H->>I: TryLockCheckoutAsync(customerId, 30s)
  I->>DB: SET minishop:checkout-lock:{userId} NX
  Note over H: Đã khoá → 409 order.checkout_in_progress
  H->>I: cartStore.GetAsync (giỏ trống → 400 order.empty_cart)
  H->>I: products.GetByIdsAsync (đọc DB, không qua cache)
  H->>D: ShippingInfo.Create, OrderLine.From(product, qty) — chụp tên + giá (R1)
  H->>D: Order.Create(customerId, shipping, lines)
  Note over D: SP ẩn/xoá → DomainException → 409 order.product_unavailable (R3)
  H->>I: orders.Add(order), unitOfWork.SaveChangesAsync
  I->>DB: INSERT orders + order_items (1 transaction, AuditInterceptor)
  H->>I: RemoveOrderedAsync (chỉ bỏ dòng đã đặt), UnlockCheckoutAsync
  H-->>API: PlaceOrderResult(OrderId, Status=New, Total…)
  API-->>SPA: 201 Created, Location /api/v1/orders/mine/{id}
  SPA->>K: Toast mã đơn, chuyển tới /orders/{orderId}
```

Lỗi nghiệp vụ được `ApiExceptionHandler` đổi thành ProblemDetails (RFC 9457) có `code` ổn định. Redis không tới được thì trả 503.

## Chạy nhanh (1 lệnh, chỉ cần Docker)

```bash
docker compose up --build -d        # api + web + postgres + redis; lần đầu build khoảng 3–6 phút
docker compose ps                   # chờ cả 4 service báo (healthy)
```

Mở <http://localhost:8080> và đăng nhập bằng tài khoản demo bên dưới. Không cần file `.env` (mọi biến có giá trị mặc định cho demo, xem `.env.example`). Cổng 8080 bận thì chạy `WEB_PORT=8081 docker compose up --build -d`. Đụng subnet thì đặt `COMPOSE_SUBNET=172.29.0.0/16`. Dừng: `docker compose down` (giữ dữ liệu).

Cổng web mặc định chỉ bind `127.0.0.1` (máy khác trong LAN không vào được), vì khoá JWT và mật khẩu admin mặc định là công khai. Chỉ đặt `WEB_BIND=0.0.0.0` khi đã đặt `JWT_SIGNING_KEY` và `SEED_ADMIN_PASSWORD` riêng (trong `.env`, trước lần chạy đầu). Cookie refresh có cờ `Secure` nên trình duyệt chỉ gửi trên `http://localhost` hoặc HTTPS: truy cập qua `http://<ip-LAN>` cần thêm TLS phía trước. Postgres/Redis không mở cổng host ở lệnh này, nên máy đã có sẵn Postgres/Redis vẫn chạy được.

### URL

| URL | Nội dung |
|---|---|
| <http://localhost:8080> | Cửa hàng (SPA); khu quản trị ở `/admin` (chỉ Admin) |
| <http://localhost:8080/health> | Health = `/health/ready`: PostgreSQL + Redis (200 hoặc 503) |
| <http://localhost:8080/health/live> | Liveness, không kiểm dependency (healthcheck của container api) |
| `http://localhost:5047/scalar` | Scalar UI + `/openapi/v1.json`, **chỉ khi API chạy ở Development** (chạy dev bên dưới). Compose chạy `Production` nên tắt; nginx không proxy `/scalar` |

## Tài khoản demo (chỉ dev)

Khi chạy ở Development (hoặc trong container), API tự áp migration và seed dữ liệu mẫu: 2 role, 2 tài khoản, 5 danh mục, 20 sản phẩm (2 sản phẩm ẩn). Seed idempotent, chạy lại không nhân đôi dữ liệu.

| Email | Role | Mật khẩu mặc định (dev) | Biến môi trường |
|---|---|---|---|
| `admin@minishop.local` | Admin | `Admin@123456` | `Seed__AdminPassword` (compose: `SEED_ADMIN_PASSWORD`) |
| `customer@minishop.local` | Customer | `Customer@123456` | `Seed__CustomerPassword` (compose: `SEED_CUSTOMER_PASSWORD`) |

Hai tài khoản seed đăng nhập được ngay. Tài khoản mới đăng ký ở `/register` được tạo ngay (role Customer) và đăng nhập được liền.

Mật khẩu mặc định chỉ nằm trong `appsettings.Development.json`, `compose.yaml` (`${VAR:-…}`) và `.env.example`. Môi trường khác phải đặt bằng biến môi trường. Mật khẩu chỉ được dùng khi tạo tài khoản lần đầu.

## Chạy khi phát triển

Host không cần cài .NET: `scripts/dotnet.sh` chạy `dotnet` trong container `mcr.microsoft.com/dotnet/sdk:10.0.404`. Script là bash, nên trên Windows hãy chạy trong Git Bash hoặc WSL. Frontend cần Node ≥ 22.22 (CI dùng 22.23.5).

```bash
# 1. Hạ tầng: postgres + redis, mở cổng 127.0.0.1:5432/6379 (compose.dev.yaml)
docker compose -f compose.yaml -f compose.dev.yaml up -d postgres redis

# 2. API ở Development (migrate + seed, bật Scalar) tại http://localhost:5047
#    dotnet.sh không publish cổng, nên dùng docker run cùng image SDK:
docker run --rm -it -v "$PWD":/repo -w /repo -v minishop-nuget:/root/.nuget/packages \
  -p 127.0.0.1:5047:8080 --add-host=host.docker.internal:host-gateway \
  -e ASPNETCORE_ENVIRONMENT=Development -e ASPNETCORE_URLS=http://+:8080 \
  mcr.microsoft.com/dotnet/sdk:10.0.404 dotnet run --project backend/src/MiniShop.Api --no-launch-profile

# 3. Frontend tại http://localhost:5173 (Vite proxy /api, /uploads → :5047; đổi bằng MINISHOP_API_URL)
cd frontend && npm ci && npm run dev
```

Sinh lại client API sau khi đổi endpoint: `npm run openapi:export` rồi `npm run gen:api` (orval, từ `frontend/openapi/v1.json`).

## Test và kiểm tra chất lượng

| Bộ | Lệnh | Số test hiện tại |
|---|---|---|
| Backend: unit (Domain) + integration (API thật, Postgres/Redis qua Testcontainers) + architecture | `./scripts/dotnet.sh test backend/MiniShop.slnx` | 878 |
| Frontend: Vitest + Testing Library + MSW | `cd frontend && npm run test -- --run` | 458 |
| Gateway nginx (trên stack compose đang chạy) | `node --test scripts/tests/gateway.test.mjs` | 42 |
| Chính sách giấy phép | `node --test scripts/tests/license-policy.test.mjs` | 19 |
| E2E Playwright luồng chính (trên stack compose đang chạy) | `cd frontend && E2E_BASE_URL=http://localhost:8080 npm run test:e2e` | 1 kịch bản |

Kiểm tra khác: `./scripts/dotnet.sh format backend/MiniShop.slnx --verify-no-changes`; `cd frontend && npm run typecheck && npm run lint && npm run format:check && npm run build && npm run size` (ngân sách 200 KB gzip, hiện khoảng 181 KB tải đầu, 188 KB kèm route đầu tiên); smoke "1 lệnh": `./scripts/compose-smoke.sh --build`. Biến cho gateway test và cách chạy trên project tạm nằm ở đầu file `scripts/tests/gateway.test.mjs`.

**CI** (`.github/workflows/ci.yml`, mỗi PR và push vào `main`, quyền `contents: read`, action ghim SHA) có 5 job:

| Job | Nội dung |
|---|---|
| `backend` | restore → build Release (warning = lỗi) → `dotnet format --verify-no-changes` → test unit + integration |
| `frontend` | `npm ci --ignore-scripts` → `npm audit --omit=dev --audit-level=high` → typecheck → lint → format:check → Vitest → build → bundle budget |
| `images` | build image api + web (không push) → `scripts/compose-smoke.sh` → gateway test → Trivy (chặn HIGH/CRITICAL đã có bản vá) |
| `licenses` | license policy test → báo cáo giấy phép NuGet + npm (`scripts/licenses/`), chặn giấy phép cấm/chưa duyệt |
| `e2e` | (sau `images`) build image từ cache → compose smoke → cài Chromium headless shell → `npx playwright test`; lỗi thì upload report + trace |

Dependabot (`.github/dependabot.yml`) cập nhật nuget, npm, github-actions, docker. Branch protection (PR bắt buộc, 4 check phải xanh; `e2e` nên thêm sau khi đã chạy xanh trên GitHub) bật trong Settings → Branches của repo GitHub.

## Cấu trúc thư mục

```text
backend/
  src/MiniShop.Domain/          # Entity, Value Object, state machine đơn (không phụ thuộc gì)
  src/MiniShop.Application/     # Command/Query + handler, validator, interface (Abstractions/)
  src/MiniShop.Infrastructure/  # EF Core + migration/seed, Identity/JWT, Redis cart, HybridCache, lưu file
  src/MiniShop.Api/             # Minimal API (Endpoints/), middleware, bảo mật, health
  tests/                        # MiniShop.Domain.Tests, MiniShop.Api.IntegrationTests
  Dockerfile                    # multi-stage sdk → aspnet, user non-root
frontend/
  src/app/                      # router, layout, provider
  src/features/                 # catalog, cart, orders, auth, admin
  src/shared/                   # api (client orval sinh), auth, components, lib
  nginx/, Dockerfile            # nginx-unprivileged: SPA + proxy /api
scripts/                        # dotnet.sh, compose-smoke.sh, licenses/, tests/
compose.yaml, compose.dev.yaml  # stack đầy đủ / cổng dev cho postgres+redis
docs/                           # adr/, commit-log.md
```

## Tài liệu

| Tài liệu | Nội dung |
|---|---|
| [.github/pull_request_template.md](.github/pull_request_template.md) | Mẫu mô tả PR |
| `artifacts/licenses*/licenses.md` | Báo cáo giấy phép package, sinh bởi `scripts/licenses/license-report.mjs` (local/CI, không commit) |
| [CONTRIBUTING.md](CONTRIBUTING.md) | Quy trình branch, PR, Conventional Commits |
| [CHANGELOG.md](CHANGELOG.md) | Release notes v1.0.0 (viết tay) |
| [docs/commit-log.md](docs/commit-log.md) | Nhật ký toàn bộ commit, sinh bằng git-cliff (`./scripts/changelog.sh`) |

## Quyết định kiến trúc (ADR)

| # | Quyết định |
|---|---|
| [0001](docs/adr/0001-minimal-api.md) | Dùng Minimal API thay vì Controller |
| [0002](docs/adr/0002-mediator-instead-of-mediatr.md) | Dùng `Mediator` (source generator, MIT) thay vì MediatR (license thương mại) |
| [0003](docs/adr/0003-dotnet-sdk-in-docker.md) | Chạy .NET SDK qua Docker (`scripts/dotnet.sh`) thay vì cài lên máy |
| [0004](docs/adr/0004-product-search-pg-trgm.md) | Tìm sản phẩm bằng `ILIKE '%…%'` + index GIN `pg_trgm` |
| [0005](docs/adr/0005-shop-time-zone.md) | Một múi giờ cố định cho shop (`Asia/Ho_Chi_Minh`) khi chia "ngày" nghiệp vụ |

Các lựa chọn khác: refresh token trong cookie `HttpOnly; Secure; SameSite=Strict`, access token chỉ ở memory; proxy cùng origin qua nginx; đơn của người khác trả 404 thay vì 403; Redis ghim 7.2 (bản cuối giấy phép BSD).

## Bắt buộc / Nâng cao: đã làm gì

**Bắt buộc (đã xong):** đủ 19 chức năng và 3 quy tắc. Quy tắc R1: giá và tên được chụp vào `order_items` lúc đặt. R2: chỉ xem/huỷ đơn của mình, chỉ khi đơn còn "Mới"; đơn của người khác trả 404, sai trạng thái trả 409. R3: sản phẩm ẩn không hiện và không đặt được.

Đã có thêm: 4 project Clean Architecture với CPM và `TreatWarningsAsErrors`; DDD (`Order` aggregate, `Money`, `Email`, state machine); CQRS với `Mediator`; FluentValidation; ProblemDetails; Identity + JWT 15 phút + refresh rotation (lưu hash); policy Admin/Customer; EF Core 10 + Npgsql (soft delete, audit interceptor, migrate + seed khi khởi động); giỏ Redis có TTL; HybridCache (L1 + Redis) invalidate theo tag; Serilog JSON + correlation id; health checks; upload ảnh kiểm magic bytes, giới hạn 2 MB, lưu trong volume. Frontend: React Router (guard + lazy), TanStack Query, Zustand, client orval, interceptor refresh single-flight, RHF + Zod map lỗi server vào field, Tailwind + shadcn/ui, skeleton/empty/toast/Error Boundary. Hạ tầng: Dockerfile multi-stage non-root, compose có healthcheck, CI, Dependabot, ADR.

**Nâng cao đã làm:**
- Backend: pipeline behavior Logging + Validation; Mapperly projection; optimistic concurrency `xmin` → 409; rate limit đăng nhập/đăng ký theo IP thật (ForwardedHeaders); refresh token reuse detection (thu hồi cả family); architecture test; pg_trgm.
- Frontend: optimistic update giỏ có rollback; prefetch chi tiết khi hover; đồng bộ đăng xuất đa tab (BroadcastChannel + Web Locks); Vitest; Lighthouse 100/100/96 qua nginx.
- DevOps: Trivy; báo cáo và chính sách giấy phép trong CI; compose smoke + gateway test trong CI; `npm audit` cho dependency production; nhật ký commit tự sinh bằng git-cliff chạy trong Docker (`./scripts/changelog.sh`, N9).
- E2E Playwright (T6.7/N4): đăng ký → đăng nhập → thêm giỏ → đặt hàng → admin xác nhận → khách nhận toast realtime, tải lại vẫn thấy "Đã xác nhận". Chạy trên stack compose thật, có job `e2e` trong CI.
- Xem log có cấu trúc bằng Seq (N5, tuỳ chọn): `SEQ_ACCEPT_EULA=Y SEQ_SERVER_URL=http://seq:5341 docker compose --profile observability up -d`, mở `http://localhost:8081`, lọc `CorrelationId = '<id>'`. Mặc định tắt; Seq **không phải mã nguồn mở**: bản Individual miễn phí cho cá nhân/dev theo EULA của Datalust.
- Domain event `OrderPlaced` được raise trong `Order.Create` và dispatch sau khi `SaveChanges` commit thành công (`DomainEventDispatcher`).
- Cập nhật trạng thái đơn theo thời gian thực bằng SignalR: admin đổi trạng thái → event `OrderStatusChanged` → hub `/api/v1/hubs/orders` đẩy tới đúng khách; SPA hiện toast và tải lại danh sách đơn.
- Output caching cho catalog công khai (N10): `GET /products`, `/products/{id}`, `/categories` của khách ẩn danh trả lại response đã lưu (TTL 30 giây, in-memory 32 MB). Request có `Authorization`/`Cookie` không dùng cache. Admin sửa/ẩn/xoá sản phẩm hoặc danh mục → xoá theo tag ngay, sản phẩm ẩn biến mất tức thì. Chạy nhiều instance thì cần Redis store.
- i18n Tiếng Việt / English (N10): bộ chọn ngôn ngữ trên header, mặc định Tiếng Việt, lựa chọn lưu trong localStorage và đồng bộ `<html lang>`. Lớp i18n tự viết, typed (thiếu khoá bản dịch là lỗi biên dịch), có nội suy và số nhiều; giá vẫn là VND, định dạng theo ngôn ngữ. Từ điển English tải lazy. Lỗi do server trả (ProblemDetails) giữ nguyên văn.
- Thống kê đơn theo ngày cho admin (N10, phần backend): `GET /api/v1/admin/orders/stats/daily?from=yyyy-MM-dd&to=yyyy-MM-dd`, mặc định 30 ngày gần nhất, tối đa 90 ngày. Ngày chia theo giờ Việt Nam (ADR-0005), gộp bằng `GROUP BY` trong PostgreSQL, ngày không có đơn trả 0. Doanh thu không tính đơn đã huỷ.
- Biểu đồ đơn theo ngày cho admin (N10): trang `/admin/stats` (menu "Thống kê") với preset 7/30/90 ngày hoặc chọn từ ngày/đến ngày. Biểu đồ cột số đơn + đường doanh thu vẽ bằng SVG thuần, không thêm thư viện chart. Dùng được bằng bàn phím (mũi tên/Home/End, tooltip từng ngày), có bảng số liệu tương đương cho trình đọc màn hình, màu đọc được ở cả chế độ Sáng/Tối, ở màn 375px thì cuộn trong khung biểu đồ.
- Đăng nhập bằng Google (N11), **chỉ cho Customer**: nút "Đăng nhập bằng Google" ở `/login` và `/register` là link `GET /api/v1/auth/google?returnUrl=…`. Backend chạy OAuth2 authorization code flow (state, correlation cookie, PKCE), rồi phát cùng cookie refresh như đăng nhập mật khẩu. Email của Admin bị từ chối (`/login?error=google_not_allowed`). Email đã thuộc một Customer thì chỉ được gắn khi Google báo `email_verified`. Có rate limit riêng 10 lần/phút/IP.
  - **Mặc định tắt.** Không có `GOOGLE_CLIENT_ID`/`GOOGLE_CLIENT_SECRET` thì app vẫn chạy bình thường, nút Google đưa về `/login?error=google_failed`.
  - **Cách bật:** tạo OAuth Client ID loại *Web application* trên Google Cloud Console. Khai redirect URI `http://localhost:8080/api/v1/auth/google/callback` (compose; đổi `WEB_PORT` thì đổi cổng theo) và `http://localhost:5173/api/v1/auth/google/callback` (Vite dev). Đặt hai biến trong `.env` (file đã ignore, không commit), rồi chạy lại `docker compose up -d`.
  - Phải mở app bằng đúng `http://localhost:<cổng>`: Google chỉ nhận `http` với `localhost`, nên `127.0.0.1` hay IP LAN sẽ bị `redirect_uri_mismatch`. Consent screen ở chế độ Testing chỉ cho tài khoản nằm trong danh sách test user.

- Thanh tiến trình trạng thái đơn (28/11) ở trang chi tiết đơn của khách và của admin: bước đã qua có tick xanh, bước hiện tại có vòng sáng + chấm nhấp nháy (`aria-current="step"`), bước chưa tới màu xám; đơn huỷ hiện `Mới ✓ → Đã huỷ ✕`. Cập nhật realtime theo SignalR như badge.

**Chưa làm:** OpenTelemetry tracing (package chưa duyệt), reset mật khẩu, MinIO, .NET Aspire.

## Ghi chú SEO

Frontend là SPA render phía client (đề bài chấp nhận). Crawler không chạy JS chỉ nhận một `index.html` gần như rỗng, nên **trang sản phẩm chưa được tối ưu SEO**.

**Đã làm (SEO cơ bản, 30/11):**

| Việc | Ở đâu | Tác dụng |
|---|---|---|
| `robots.txt` | `frontend/public/robots.txt` | Cho crawl `/` và `/products/:id`, chặn `/api/`. Cố ý **không** `Disallow` trang riêng tư: bị chặn crawl thì bot không đọc được header `noindex` bên dưới. |
| Meta description tĩnh | `frontend/index.html` | Kết quả tìm kiếm có một câu mô tả shop thay vì để trống. |
| `X-Robots-Tag: noindex, nofollow` cho trang riêng tư | `frontend/nginx/default.conf` (`map $request_uri`) | `/cart`, `/checkout`, `/orders…`, `/admin…`, `/login`, `/register` không lọt vào kết quả tìm kiếm. Dùng header ở nginx thay vì `<meta>` chèn bằng JS vì mọi route trả cùng một `index.html`. |
| Tiêu đề tab theo trang | `useDocumentTitle` (có từ trước) | Bot có chạy JS (Google) thấy tiêu đề riêng, vd. tên sản phẩm. |

Gateway test (`scripts/tests/gateway.test.mjs`, nhóm "SEO cơ bản") kiểm: trang riêng tư có header đúng 1 lần và vẫn đủ header bảo mật; `/`, `/products/1`, `/cartoon`, `/administrator` không có header; nội dung `robots.txt`; có meta description.

**Có thể làm nhưng chưa làm:**

1. **Meta và ảnh riêng cho từng sản phẩm** (`<title>`, description, Open Graph, canonical) để Google đọc ổn định và link chia sẻ lên Facebook/Zalo có ảnh, tên, giá. Bot mạng xã hội không chạy JS, nên việc này bắt buộc phải có HTML dựng sẵn ở server. Đây là phần quan trọng nhất và **cần Next.js** (mục dưới).
2. **Chuyển trang công khai sang Next.js (App Router), giữ nguyên API .NET:**
   - `/products/[id]` dùng SSG + ISR (`revalidate`, hoặc `revalidateTag` khi admin sửa sản phẩm). `/` (danh sách, lọc, tìm) dùng SSR.
   - `generateMetadata` cho title/description/OG/canonical; JSON-LD `Product` + `Offer` (giá, còn hàng); `sitemap.ts` sinh từ danh sách sản phẩm; `robots.ts`.
   - Server Next gọi API qua mạng nội bộ compose (`http://api:8080`). Nginx chuyển `/` và `/products/` sang Next, còn `/api`, giỏ hàng, đặt hàng, admin vẫn là SPA hiện tại. Tách dần từng trang, không viết lại toàn bộ.
   - Đăng nhập vẫn như cũ: access token chỉ trong bộ nhớ, refresh token ở cookie HttpOnly.
   - Đánh đổi: thêm một service Node trong compose, cache có hai tầng (ISR của Next + HybridCache của API), CI và E2E phải chạy thêm.
3. **`sitemap.xml`** liệt kê mọi sản phẩm. Làm được ngay bằng một endpoint ở API, nhưng ít giá trị khi trang sản phẩm chưa có nội dung trong HTML. Nên làm cùng Next.js.
4. **JSON-LD trong SPA hiện tại:** không làm. CSP đang là `script-src 'self'`, nên `<script type="application/ld+json">` inline sẽ bị chặn, mà nới CSP là đi ngược yêu cầu bảo mật.
5. **Prerender hoặc trả HTML riêng cho bot** (dynamic rendering) để khỏi đổi framework: không chọn. Dễ lệch dữ liệu với bản thật, và Google không còn khuyến nghị cách này.
6. **URL theo slug** (`/products/ao-thun-trang` thay vì `/products/1`): cần thêm cột `Slug` (unique) và đổi route. Lợi ích SEO nhỏ, để làm cùng Next.js.

## Giới hạn đã biết

- Thời gian "≤ 15 phút trên máy sạch thật" và việc CI xanh trên GitHub chưa được người dùng kiểm. Lần đo cuối (T7.4, 25/11/2026, clone mới, Colima, base image đã có sẵn): `--build` có cache 27 s tới healthy. Build `--no-cache` mất 61 s, cộng 17 s tới healthy, tổng 78 s.
- Không có HTTPS; cookie `Secure` làm phiên không refresh được khi truy cập qua IP LAN. Nếu triển khai thật thì cần TLS ở phía trước.
- Trên Docker Desktop/Colima, mọi request từ host đi vào nginx với cùng IP gateway, nên dùng chung bucket rate limit đăng nhập (5 lần/phút).
- Ảnh của sản phẩm đã xoá mềm chưa được dọn khỏi volume.
- Nếu frontend đổi `PAGE_SIZE` khác 12 thì danh sách không còn khớp cache prefetch.
- Chưa thử tay: Safari và nhiều tab cùng refresh (Web Locks); focus sau khi huỷ đơn ở trang admin; bảng đơn admin ở màn 375 px.
- Từng gặp test backend chập chờn (4 test ở T2.4 và một lượt ở cổng G6; 43 test `AdminProductApiTests` đỏ 0 ms ở T5.2), chưa tái hiện được; log được lưu ở mỗi lượt chạy.
- SignalR (N8) đã chạy trọn luồng trên Chromium trong E2E Playwright (toast khi admin xác nhận); chưa thử tay trên Safari/Firefox.
- Đăng nhập Google (N11) mới kiểm bằng test với handler Google giả (`FakeGoogleHandler`) và bằng nhánh "chưa cấu hình" trên compose. Chưa thử với Google thật, nên việc cookie `ms_refresh` (SameSite=Strict) được đặt sau chuỗi redirect từ Google trên Chrome/Safari chưa được xác nhận. Tài khoản tạo qua Google không có mật khẩu và chưa có chức năng "đặt mật khẩu".
- JWT của hub đi trong query `access_token` (WebSocket không đặt được header). Access log nginx dùng định dạng không có query (gateway test kiểm), error log của location hub chỉ ghi mức `crit`, API ghim `Hosting.Diagnostics` ở Warning. Còn lại: khi API không tới được, error log nginx của các route `/api/` khác vẫn in dòng request kèm query (không chứa token).
- Đăng nhập khi tài khoản đang bị lockout chưa dùng bước verify giả, nên thời gian phản hồi có thể khác (ngoài phạm vi đề).
- Key Data Protection nằm trong filesystem của container api (không có volume), nên log có Warning về DataProtection. Từ N11, `state` của OAuth và cookie tạm `ms_external` được mã hoá bằng key này: nếu api restart đúng lúc người dùng đang ở trang Google thì lần đó báo `google_failed`, bấm lại là được. Chạy nhiều instance thì phải dùng chung key (`PersistKeysTo…`).
