import { getLocale, INTL_LOCALE, type Locale } from '@/shared/i18n';

/** Mỗi locale một formatter (tạo `Intl.*Format` tốn hơn gọi `format`) — chỉ có 2 locale nên cache đơn giản. */
function cached<T>(create: (locale: Locale) => T): (locale: Locale) => T {
  const cache = new Map<Locale, T>();
  return (locale) => {
    let value = cache.get(locale);
    if (value === undefined) {
      value = create(locale);
      cache.set(locale, value);
    }
    return value;
  };
}

// Tiền luôn là VND (số nguyên đồng — giá bán ở Việt Nam); chỉ cách viết đổi theo ngôn ngữ.
const vnd = cached(
  (locale) =>
    new Intl.NumberFormat(INTL_LOCALE[locale], {
      style: 'currency',
      currency: 'VND',
      maximumFractionDigits: 0,
    }),
);

// Giờ Việt Nam ở cả hai ngôn ngữ: shop và đơn hàng ở Việt Nam, không đổi giờ theo máy người xem.
const dateTime = cached(
  (locale) =>
    new Intl.DateTimeFormat(INTL_LOCALE[locale], {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
      timeZone: 'Asia/Ho_Chi_Minh',
    }),
);

/**
 * Định dạng số tiền VND theo ngôn ngữ giao diện: vi `1.250.000 ₫`, en `₫1,250,000`.
 * Không truyền `locale` → ngôn ngữ hiện tại (component gọi trong render đã đăng ký `useT()` nên tự vẽ lại).
 */
export function formatVnd(amount: number, locale: Locale = getLocale()): string {
  return vnd(locale).format(amount);
}

/** Ngày giờ (giờ Việt Nam): vi `14:30 15/11/2026`, en `11/15/2026, 02:30 PM`. */
export function formatDateTime(iso: string, locale: Locale = getLocale()): string {
  return dateTime(locale).format(new Date(iso));
}

const integer = cached((locale) => new Intl.NumberFormat(INTL_LOCALE[locale]));

/** Số nguyên có phân nhóm: vi `1.234`, en `1,234`. */
export function formatNumber(value: number, locale: Locale = getLocale()): string {
  return integer(locale).format(value);
}

const compact = cached(
  (locale) =>
    new Intl.NumberFormat(INTL_LOCALE[locale], { notation: 'compact', maximumFractionDigits: 1 }),
);

/** Số rút gọn cho nhãn trục biểu đồ: vi `1,2 Tr`, en `1.2M`. */
export function formatCompactNumber(value: number, locale: Locale = getLocale()): string {
  return compact(locale).format(value);
}

/** Kiểu hiển thị NGÀY LỊCH (không có giờ). */
export type CalendarDateStyle = 'short' | 'medium' | 'long';

const calendarDate = cached((locale) => ({
  // vi `26/11/2026`, en `11/26/2026` — bảng số liệu (dạng `short` bỏ năm từ đây).
  medium: new Intl.DateTimeFormat(INTL_LOCALE[locale], {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    timeZone: 'UTC',
  }),
  // vi `Thứ 5, 26/11/2026`, en `Thu, 11/26/2026` — tooltip, nhãn đọc màn hình.
  long: new Intl.DateTimeFormat(INTL_LOCALE[locale], {
    weekday: 'short',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    timeZone: 'UTC',
  }),
}));

/**
 * Định dạng NGÀY LỊCH `yyyy-MM-dd` (vd. ngày thống kê do server chia theo giờ shop).
 * Không dùng `new Date('2026-11-26')` rồi format theo múi giờ máy: chuỗi đó là nửa đêm UTC, máy ở múi giờ âm
 * (Mỹ) sẽ hiện thành 25/11. Ở đây dựng mốc UTC từ năm/tháng/ngày và format cũng theo UTC → luôn đúng ngày.
 * Chuỗi sai dạng → trả nguyên văn.
 */
export function formatCalendarDate(
  isoDate: string,
  style: CalendarDateStyle = 'medium',
  locale: Locale = getLocale(),
): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate);
  if (!match) return isoDate;
  const utc = Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3]));
  const formats = calendarDate(locale);
  if (style !== 'short') return formats[style].format(utc);
  // Nhãn trục vi `26/11`, en `11/26`: ICU vi-VN cho {day, month} là `26-11` (khác dạng có năm) → lấy dạng có năm
  // rồi bỏ phần năm và dấu ngăn kề nó, cùng kiểu với bảng số liệu.
  const parts = formats.medium.formatToParts(utc);
  const year = parts.findIndex((p) => p.type === 'year');
  const separator = parts[year - 1]?.type === 'literal' ? year - 1 : year + 1;
  return parts
    .filter((_, i) => i !== year && i !== separator)
    .map((p) => p.value)
    .join('');
}
