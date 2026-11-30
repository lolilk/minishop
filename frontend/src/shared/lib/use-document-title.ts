import { useEffect } from 'react';

export const APP_NAME = 'MiniShop';

/** Chuỗi `<title>`: "Giỏ hàng · MiniShop"; không có tiêu đề riêng → "MiniShop". */
export function documentTitle(title?: string): string {
  return title ? `${title} · ${APP_NAME}` : APP_NAME;
}

/**
 * Đặt `document.title` theo màn đang hiển thị (WCAG 2.4.2 — trình đọc màn hình đọc title khi đổi route,
 * tab trình duyệt và lịch sử phân biệt được trang). Mỗi trang gọi đúng một lần; trang có dữ liệu động
 * (chi tiết sản phẩm/đơn) truyền tên khi đã tải xong.
 */
export function useDocumentTitle(title?: string): void {
  useEffect(() => {
    document.title = documentTitle(title);
  }, [title]);
}
