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
## Luồng đặt hàng (PlaceOrder) qua 4 tầng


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
## Chạy nhanh (thiết bị cần có sẵn Docker)

```bash
docker compose up --build -d        # api + web + postgres + redis;
```




