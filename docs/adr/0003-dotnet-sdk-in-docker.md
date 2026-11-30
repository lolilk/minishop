# ADR-0003: Chạy .NET SDK qua Docker container (`scripts/dotnet.sh`) thay vì cài lên host

- **Trạng thái:** Đã chấp nhận
- **Ngày:** 2026-11-14

## Bối cảnh

Máy dev của dự án **không cài .NET SDK**, chỉ có Docker (qua Colima). Backend cần .NET 10 SDK cho `restore`, `build`, `format`, `test`, `ef migrations`. Người review/chấm bài cũng có thể không có đúng version SDK trên máy.

## Quyết định

Mọi lệnh `dotnet` chạy qua `scripts/dotnet.sh`. Script chạy `docker run --rm` với image SDK **ghim version** (`mcr.microsoft.com/dotnet/sdk:10.0.404`, có thể đổi bằng biến `SDK_IMAGE`), mount repo vào `/repo`, giữ nguyên thư mục làm việc tương đối, và cache NuGet/dotnet tools bằng volume có tên (`minishop-nuget`, `minishop-dotnet-tools`).

## Lý do

- **Máy dev không cần cài SDK:** chỉ cần Docker, vốn đã bắt buộc cho `docker compose`.
- **Môi trường đồng nhất:** mọi người (và CI, Dockerfile build stage) dùng cùng một SDK, tránh lỗi "chạy được trên máy tôi" do khác version.
- **Ghim version image:** nâng SDK là một thay đổi có chủ đích, review được (một dòng trong script), Dependabot có thể theo dõi.

## Hệ quả

- **Tích cực:** onboarding nhanh; không làm bẩn máy host; tái lập được.
- **Tiêu cực / cần lưu ý:**
  - Chậm hơn chạy native một chút (khởi động container, file share giữa macOS và VM). Volume cache NuGet giảm phần lớn chi phí restore.
  - Từ trong container, `localhost` là chính container: kết nối tới PostgreSQL/Redis của compose phải dùng `host.docker.internal` (script đã thêm `--add-host=host.docker.internal:host-gateway`).
  - Script mount `/var/run/docker.sock` để Testcontainers chạy được trong test tích hợp — container SDK có quyền điều khiển Docker của host; chỉ chạy với mã nguồn tin cậy.
  - IDE trên host (IntelliSense, debug) vẫn cần SDK riêng nếu muốn dùng; đây là lựa chọn cá nhân, không bắt buộc.

## Phương án đã cân nhắc

| Phương án | Kết luận |
|---|---|
| Cài .NET SDK lên host (installer/Homebrew) | Không chọn: máy dev không cài; khó đồng nhất version |
| Dev Container (VS Code) | Không chọn: phụ thuộc IDE; script đơn giản hơn và dùng được từ terminal/agent |
| `dotnet-install.sh` vào thư mục repo | Không chọn: tải script qua mạng rồi chạy (`curl … \| sh`) trái quy định an toàn của dự án |
| **Script `docker run` với image SDK ghim version** | **Chọn** |
