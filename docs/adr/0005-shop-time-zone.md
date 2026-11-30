# ADR-0005: Một múi giờ cố định cho shop — `Asia/Ho_Chi_Minh`

- **Trạng thái:** Đã chấp nhận
- **Ngày:** 2026-11-26

## Bối cảnh

N10 thêm thống kê đơn theo ngày cho admin. "Ngày" phụ thuộc múi giờ: đơn đặt lúc 23:30 giờ Việt Nam ngày 01/03 có
`created_at` là `2026-03-01T16:30:00Z`, nhưng đơn đặt lúc 00:30 ngày 02/03 lại là `2026-03-01T17:30:00Z`. Nhóm theo
ngày UTC sẽ gộp cả hai vào 01/03, sai với cảm nhận của chủ shop.

Hiện trạng: DB lưu `timestamptz` (UTC); container API chạy UTC; frontend đã cố định `Asia/Ho_Chi_Minh` khi hiển thị
ngày giờ (`order-format.ts`). Backend chưa có khái niệm múi giờ nào.

## Quyết định

- Shop có **một** múi giờ cố định `Asia/Ho_Chi_Minh`, khai báo tại `MiniShop.Application/Common/ShopTimeZone.cs`
  (hằng `Id`, `Today(TimeProvider)`, `StartOfDayUtc(DateOnly)`). Không đưa vào cấu hình vì đề chỉ có một shop ở Việt Nam.
- DB vẫn lưu UTC. Chỉ đổi múi giờ ở **biên**: lọc theo mốc UTC tính sẵn (`StartOfDayUtc`), nhóm bằng
  `(created_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date` trong PostgreSQL.
- "Hôm nay" (khoảng mặc định của thống kê) lấy từ `TimeProvider` rồi đổi sang giờ shop, nên test cố định được thời gian.
- Máy thiếu tzdata thì `ShopTimeZone` dùng múi tự tạo UTC+7. Việt Nam không có giờ mùa hè từ 1975, nên kết quả không đổi.

## Hệ quả

- **Tích cực:** frontend và backend cùng một định nghĩa "ngày". Ngày trên biểu đồ khớp ngày hiển thị trong bảng đơn.
  PostgreSQL tự tra múi giờ, nên SQL không phụ thuộc tzdata của máy API.
- **Tiêu cực / cần lưu ý:**
  - Muốn bán ở nhiều múi giờ thì phải chuyển `ShopTimeZone` thành cấu hình (hoặc theo từng shop) và truyền vào query.
  - Biểu thức `AT TIME ZONE` trên `created_at` không dùng được index `(status, created_at)` cho phần nhóm. Phần lọc theo
    khoảng UTC thì có thể dùng index nếu sau này thêm index riêng trên `created_at`. Hiện với ≤ 90 ngày dữ liệu demo,
    seq scan là đủ; cần thì đo `EXPLAIN ANALYZE` trước khi thêm index.

## Phương án đã cân nhắc

| Phương án | Ưu điểm | Nhược điểm | Kết luận |
|---|---|---|---|
| Nhóm theo ngày UTC | Đơn giản nhất | Đơn từ 00:00 đến 07:00 giờ VN rơi sang ngày hôm trước | Loại |
| Client gửi múi giờ (`?tz=`) | Linh hoạt theo người xem | Hai admin thấy hai con số khác nhau cho cùng "ngày"; phải validate tên múi giờ | Không chọn |
| Cộng cứng `+ interval '7 hours'` | Không cần tzdata | Giấu ý nghĩa, sai nếu đổi múi giờ | Không chọn |
| **Múi giờ cố định `Asia/Ho_Chi_Minh` + `AT TIME ZONE` ở DB** | Đúng nghiệp vụ, khớp frontend, một chỗ khai báo | Một shop một múi giờ | **Chọn** |
