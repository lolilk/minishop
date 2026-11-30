# ADR-0001: Dùng Minimal API thay vì Controller cho tầng Api

- **Trạng thái:** Đã chấp nhận
- **Ngày:** 2026-11-14

## Bối cảnh

Đề bài yêu cầu chọn **Minimal API hoặc Controller** cho ASP.NET Core 10 và ghi lại lý do. Tầng Api của MiniShop có các đặc điểm:

- Mọi route nằm dưới prefix `/api/v1`, chia theo nhóm chức năng (auth, catalog, cart, orders, admin), mỗi nhóm có yêu cầu phân quyền riêng.
- Endpoint mỏng: chỉ nhận request, gửi command/query qua mediator (xem [ADR-0002](0002-mediator-instead-of-mediatr.md)) rồi trả kết quả. Logic nằm ở Application/Domain.
- Cần tài liệu OpenAPI chính xác (OpenAPI built-in `Microsoft.AspNetCore.OpenApi` + Scalar UI), lỗi trả về theo ProblemDetails (RFC 9457).
- Validation command bắt buộc bằng FluentValidation, chạy trong pipeline của mediator chứ không ở tầng HTTP.

## Quyết định

Dùng **Minimal API** cho toàn bộ project `MiniShop.Api`. Endpoint được gom theo nhóm bằng `MapGroup("/api/v1/...")`, trả kết quả bằng `TypedResults` và `Results<T1, T2, ...>`. **Không trộn** Controller với Minimal API trong cùng project.

## Lý do

- Minimal API là mặc định của template .NET 10 và là hướng Microsoft khuyên dùng cho dự án mới.
- `TypedResults` + `Results<T1, T2>` cho phép OpenAPI suy ra chính xác mọi status code/response type ngay lúc compile, không cần rải `[ProducesResponseType]`.
- `RouteGroupBuilder` gom prefix `/api/v1`, `RequireAuthorization(policy)`, tag OpenAPI và rate limit theo nhóm ở một chỗ.
- Endpoint chỉ là lớp chuyển tiếp sang mediator, nên Controller (model binding filter, action filter, base class) không đem thêm giá trị mà chỉ thêm boilerplate.
- Ít reflection hơn, khởi động nhanh hơn, thân thiện với trimming/AOT nếu sau này cần.

## Hệ quả

- **Tích cực:** code endpoint ngắn, dễ đọc theo từng nhóm; OpenAPI chính xác; phân quyền khai báo tập trung trên group.
- **Tiêu cực / cần lưu ý:**
  - Cần quy ước tổ chức file rõ ràng (mỗi nhóm một file `*Endpoints.cs` với extension method `Map...Endpoints`) để `Program.cs` không phình to.
  - Không có action filter kiểu MVC; cross-cutting concern dùng endpoint filter, middleware hoặc pipeline behavior của mediator.
  - Lỗi tập trung qua `IExceptionHandler` + ProblemDetails, không dựa vào `[ApiController]` để tự trả 400.
  - Validation dùng FluentValidation trong pipeline mediator, không dùng `AddValidation()` built-in của .NET 10 (tránh hai nơi validate).

## Phương án đã cân nhắc

| Phương án | Ưu điểm | Nhược điểm | Kết luận |
|---|---|---|---|
| **Controller (MVC)** | Quen thuộc; filter, model validation `[ApiController]` có sẵn; cấu trúc theo class rõ | Nhiều boilerplate cho endpoint mỏng; OpenAPI cần attribute thủ công; reflection nhiều hơn | Không chọn |
| **Minimal API** | Mặc định .NET 10; `TypedResults` cho OpenAPI chính xác; route group gọn | Cần tự đặt quy ước tổ chức file | **Chọn** |
| **Trộn cả hai** | Linh hoạt | Hai cách viết, hai cơ chế filter/lỗi, khó review | Loại |
| **Thư viện ngoài (FastEndpoints, Carter)** | Cấu trúc REPR sẵn có | Thêm phụ thuộc và cần duyệt giấy phép; không cần thiết với quy mô dự án | Loại |
