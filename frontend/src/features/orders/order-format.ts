import type { Locale } from '@/shared/i18n';
import { formatDateTime } from '@/shared/lib/format';

// Nhãn trạng thái đơn: khoá dịch `orderStatus.<New|Confirmed|Completed|Cancelled>` — `t(`orderStatus.${status}`)`.

/** Ngày giờ đặt/cập nhật đơn (giờ Việt Nam) theo ngôn ngữ giao diện, vd. vi `14:30 15/11/2026`. */
export function formatOrderDate(iso: string, locale?: Locale): string {
  return formatDateTime(iso, locale);
}

/**
 * Mã đơn rút gọn để hiển thị: 8 hex cuối của id (bỏ dấu `-`), viết hoa.
 * Id là UUIDv7 nên các hex đầu là timestamp (trùng nhau giữa các đơn đặt gần nhau);
 * phần cuối là bit ngẫu nhiên nên phân biệt được các đơn.
 */
export function shortOrderId(id: string): string {
  return id.replace(/-/g, '').slice(-8).toUpperCase();
}
