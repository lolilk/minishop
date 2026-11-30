import type { QueryClient } from '@tanstack/react-query';
import { qk } from '@/shared/lib/query-keys';

/**
 * Sau khi admin ghi danh mục (tạo/đổi tên/xoá): bảng danh mục admin, danh mục public (bộ lọc trang chủ,
 * select của form sản phẩm) và mọi dữ liệu sản phẩm (DTO mang `categoryName`).
 */
export function invalidateAfterCategoryChange(queryClient: QueryClient): Promise<void> {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: qk.admin.categories.all }),
    queryClient.invalidateQueries({ queryKey: qk.categories }),
    queryClient.invalidateQueries({ queryKey: qk.admin.products.all }),
    queryClient.invalidateQueries({ queryKey: qk.products.all }),
  ]).then(() => undefined);
}

/**
 * Sau khi admin ghi sản phẩm (tạo/sửa/ẩn hiện/ảnh/xoá): bảng sản phẩm admin, mọi list/detail public
 * (sản phẩm ẩn/xoá phải biến mất ở phía khách) và bảng danh mục admin (số sản phẩm mỗi danh mục).
 */
export function invalidateAfterProductChange(queryClient: QueryClient): Promise<void> {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: qk.admin.products.all }),
    queryClient.invalidateQueries({ queryKey: qk.products.all }),
    queryClient.invalidateQueries({ queryKey: qk.admin.categories.all }),
  ]).then(() => undefined);
}
