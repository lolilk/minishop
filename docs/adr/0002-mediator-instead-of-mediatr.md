# ADR-0002: Dùng `Mediator` (martinothamar) thay vì MediatR

- **Trạng thái:** Đã chấp nhận
- **Ngày:** 2026-11-14

## Bối cảnh

Đề bài yêu cầu tách Command/Query (CQRS), mỗi use case một handler, và dùng **mediator miễn phí** (thư viện miễn phí hoặc tự viết). Cần thêm pipeline behavior cho logging, validation (FluentValidation) và transaction (Unit of Work).

**MediatR** — lựa chọn phổ biến nhất trong .NET — đã chuyển sang **giấy phép thương mại từ 2025** (cùng với AutoMapper). Đề bài và danh sách package của dự án **cấm** dùng `MediatR*`.

## Quyết định

Dùng thư viện **`Mediator`** của martinothamar (giấy phép **MIT**, dùng **source generator**):

- `Mediator.Abstractions` trong `MiniShop.Application` (định nghĩa `ICommand`, `IQuery`, handler, `IPipelineBehavior`).
- `Mediator.SourceGenerator` trong project gọi `AddMediator()` (thường là `MiniShop.Api`).
- Version được ghim tập trung trong `backend/Directory.Packages.props` (CPM).

## Lý do

- **Giấy phép MIT**, miễn phí cho mọi mục đích — đáp ứng đúng yêu cầu "mediator miễn phí" và tránh rủi ro pháp lý của MediatR.
- **Source generator:** việc đăng ký và dispatch handler được sinh lúc compile, không dùng reflection lúc chạy → nhanh hơn, lỗi thiếu handler bị phát hiện sớm khi build, thân thiện với trimming/AOT.
- API gần giống MediatR (`ISender.Send`, `IPipelineBehavior`) nên dễ hiểu với người đã quen MediatR, và ví dụ/tài liệu cộng đồng vẫn áp dụng được phần lớn.
- Hỗ trợ pipeline behavior đủ cho logging, validation và transaction mà đề gợi ý.

## Hệ quả

- **Tích cực:** không phụ thuộc giấy phép thương mại; dispatch nhanh; kiểm tra handler ở compile time.
- **Tiêu cực / cần lưu ý:**
  - Chữ ký `IPipelineBehavior` khác nhau giữa các major version (v2: `Handle(message, ct, next)`, v3: `Handle(message, next, ct)`). Khi viết behavior phải đọc README đúng version đã ghim; nâng major phải xem changelog.
  - Source generator chỉ chạy trong project gọi `AddMediator()`; cấu hình sai project sẽ khiến handler không được đăng ký.
  - Reviewer và CI cần kiểm tra không có package `MediatR*` lọt vào (ví dụ `grep -rn "MediatR" backend/`).

## Phương án đã cân nhắc

| Phương án | Ưu điểm | Nhược điểm | Kết luận |
|---|---|---|---|
| **MediatR** | Phổ biến, nhiều tài liệu | Giấy phép thương mại từ 2025; bị đề và dự án cấm | Loại |
| **`Mediator` (martinothamar)** | MIT; source generator; API gần MediatR | Chữ ký behavior đổi giữa major version | **Chọn** |
| **Tự viết mediator** | Không phụ thuộc ngoài; kiểm soát hoàn toàn | Tốn công viết và test dispatch + pipeline; dễ dùng reflection kém hiệu năng | Không chọn |
| **Gọi handler trực tiếp (không mediator)** | Đơn giản nhất | Không có pipeline behavior tập trung cho validation/transaction/logging | Không chọn |
