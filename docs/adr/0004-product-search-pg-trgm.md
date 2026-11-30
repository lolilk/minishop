# ADR-0004: Tìm sản phẩm theo tên bằng `ILIKE '%từ khoá%'` + index GIN `pg_trgm`

- **Trạng thái:** Đã chấp nhận
- **Ngày:** 2026-11-14

## Bối cảnh

F3 yêu cầu tìm sản phẩm theo tên. Người dùng gõ một phần tên ("thun" phải ra "Áo thun cotton basic"), không quan tâm
hoa thường. Truy vấn tự nhiên là `name ILIKE '%thun%'`.

Ở T1.4, `products.name` có index B-tree `ix_products_name`. Cổng G1 chỉ ra: B-tree **không** dùng được cho pattern có
wildcard ở đầu (`'%x%'`), nên index đó chỉ tốn chi phí ghi mà không giúp được truy vấn nào.

## Quyết định

- Tìm kiếm là **chuỗi con, không phân biệt hoa thường**: `EF.Functions.ILike(name, "%" + escape(term) + "%", "\\")`.
  Từ khoá đi vào SQL dưới dạng **tham số**; `%`, `_`, `\` trong từ khoá được escape nên được tìm đúng nghĩa đen.
- Thay index B-tree bằng **GIN với `gin_trgm_ops`** của extension `pg_trgm`:
  `CREATE EXTENSION IF NOT EXISTS pg_trgm; CREATE INDEX ix_products_name ON products USING gin (name gin_trgm_ops);`
  (migration `AddProductNameTrigramIndex`; model khai báo `HasPostgresExtension("pg_trgm")` và
  `HasIndex(p => p.Name).HasMethod("gin").HasOperators("gin_trgm_ops")`).
- **Không** bỏ dấu (`unaccent`): "ao" không khớp "áo". Đây là quyết định sản phẩm, để ngỏ (xem Hệ quả).

## Lý do

- Giữ đúng ngữ nghĩa người dùng mong đợi (chuỗi con) — tìm theo tiền tố hay full-text cho kết quả **khác**.
- Index trigram phục vụ được cả `LIKE`/`ILIKE` có wildcard hai đầu (với từ khoá ≥ 3 ký tự), nên khi dữ liệu lớn lên
  không phải đổi truy vấn. Đã kiểm: với `enable_seqscan = off`, `EXPLAIN` của `name ILIKE '%thun%'` dùng
  `ix_products_name` (test `CatalogApiTests.Trigram_index_can_serve_substring_ilike_search`).
- `pg_trgm` là extension contrib có sẵn trong image `postgres:17-alpine` (compose và Testcontainers dùng cùng image) và là
  extension "trusted" từ PostgreSQL 13 — chủ database tạo được, không cần superuser.

## Hệ quả

- **Tích cực:** index có ích thật; contract tìm kiếm rõ ràng (chuỗi con, không phân biệt hoa thường, ký tự đặc biệt là
  ký tự thường).
- **Tiêu cực / cần lưu ý:**
  - Thêm phụ thuộc extension `pg_trgm` — PostgreSQL được quản lý (managed) phải cho phép extension này (đa số có).
  - Với dữ liệu mẫu (~20 sản phẩm), planner vẫn chọn seq scan; index chỉ có tác dụng khi bảng lớn. Chấp nhận vì chi phí
    ghi không đáng kể.
  - Từ khoá 1–2 ký tự không tận dụng được trigram (vẫn đúng kết quả, chỉ quét nhiều hơn).
  - Không bỏ dấu tiếng Việt. Nếu cần: thêm `unaccent` + hàm wrapper `IMMUTABLE` và index biểu thức trên
    `f_unaccent(lower(name))` — để làm sau nếu có yêu cầu.

## Phương án đã cân nhắc

| Phương án | Ưu điểm | Nhược điểm | Kết luận |
|---|---|---|---|
| Giữ B-tree `ix_products_name` | Không đổi gì | Không giúp `'%x%'`; tốn chi phí ghi vô ích | Loại |
| Bỏ index, chỉ `ILIKE` | Đơn giản nhất, đủ cho dữ liệu nhỏ | Seq scan mãi khi dữ liệu lớn | Không chọn |
| Chỉ tìm theo tiền tố (`'x%'` + B-tree `text_pattern_ops`) | B-tree dùng được | Đổi ngữ nghĩa: "thun" không ra "Áo thun" | Loại |
| Full-text search (`tsvector`) | Mạnh, xếp hạng được | Tách từ theo ngôn ngữ, không khớp chuỗi con; quá mức cho đề | Không chọn |
| **`ILIKE` + GIN `pg_trgm`** | Giữ ngữ nghĩa chuỗi con; index dùng được | Thêm extension | **Chọn** |
