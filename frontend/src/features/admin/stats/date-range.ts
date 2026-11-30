/**
 * Khoảng ngày của trang thống kê (N10). Mọi ngày là chuỗi NGÀY LỊCH `yyyy-MM-dd` theo giờ shop — giống hợp đồng
 * `GET /admin/orders/stats/daily` — và mọi phép cộng/trừ ngày làm trên mốc UTC, nên không bao giờ lệch một ngày
 * vì múi giờ của máy người xem.
 */

/** Múi giờ shop: server chia "ngày" theo giờ Việt Nam (ADR-0005). */
export const SHOP_TIME_ZONE = 'Asia/Ho_Chi_Minh';

/** Khớp validator backend (`GetDailyOrderStatsQuery`). */
export const STATS_MAX_DAYS = 90;
export const STATS_MIN_DATE = '2000-01-01';
export const STATS_MAX_DATE = '9998-12-31';

export const STATS_PRESETS = [7, 30, 90] as const;
export type StatsPreset = (typeof STATS_PRESETS)[number];
export const DEFAULT_PRESET: StatsPreset = 30;

const DAY_MS = 86_400_000;
const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

/** `yyyy-MM-dd` → số ngày kể từ 1970-01-01 (UTC); `undefined` nếu sai dạng hoặc không phải ngày có thật. */
function dayNumber(isoDate: string): number | undefined {
  const match = ISO_DATE.exec(isoDate);
  if (!match) return undefined;
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const utc = Date.UTC(year, month - 1, day);
  // Date.UTC tự "tràn" 2026-02-30 → 2026-03-02: so lại để loại ngày không tồn tại.
  if (fromDayNumber(utc / DAY_MS) !== isoDate) return undefined;
  return utc / DAY_MS;
}

function fromDayNumber(days: number): string {
  return new Date(days * DAY_MS).toISOString().slice(0, 10);
}

/** Ngày lịch hợp lệ trong biên server chấp nhận (2000-01-01 … 9998-12-31). */
export function isStatsDate(value: string): boolean {
  return dayNumber(value) !== undefined && value >= STATS_MIN_DATE && value <= STATS_MAX_DATE;
}

/** Cộng/trừ ngày trên ngày lịch (`2026-03-01` − 1 → `2026-02-28`). */
export function addDays(isoDate: string, days: number): string {
  const base = dayNumber(isoDate);
  if (base === undefined) throw new RangeError(`Ngày không hợp lệ: ${isoDate}`);
  return fromDayNumber(base + days);
}

/** Số ngày trong khoảng, tính cả hai đầu (`from` = `to` → 1). */
export function dayCount(from: string, to: string): number {
  const start = dayNumber(from);
  const end = dayNumber(to);
  if (start === undefined || end === undefined) return 0;
  return end - start + 1;
}

/** "Hôm nay" theo giờ shop — 23:30 UTC ngày 25 đã là ngày 26 ở Việt Nam. */
export function todayInShop(now: Date = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone: SHOP_TIME_ZONE,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(now);
  const part = (type: Intl.DateTimeFormatPartTypes) => parts.find((p) => p.type === type)?.value;
  return `${part('year') ?? ''}-${part('month') ?? ''}-${part('day') ?? ''}`;
}

/** Khoảng đang xem: preset (N ngày gần nhất tính tới hôm nay) hoặc from/to tuỳ chọn. */
export type StatsRange =
  | { kind: 'preset'; days: StatsPreset; from: string; to: string }
  | { kind: 'custom'; from: string; to: string };

function isPreset(value: number): value is StatsPreset {
  return STATS_PRESETS.some((p) => p === value);
}

export function presetRange(days: StatsPreset, today: string): StatsRange {
  return { kind: 'preset', days, from: addDays(today, -(days - 1)), to: today };
}

/**
 * Đọc khoảng từ URL (chia sẻ link, F5 không mất): `?from=…&to=…` (tuỳ chọn) hoặc `?range=7|30|90`
 * (tương đối theo hôm nay). Không có gì / giá trị lạ → 30 ngày gần nhất. from/to được giữ NGUYÊN VĂN để server
 * kiểm tra và trả 400 vào đúng ô nếu link bị sửa tay sai.
 */
export function parseStatsRange(params: URLSearchParams, today: string): StatsRange {
  const from = params.get('from');
  const to = params.get('to');
  if (from !== null || to !== null) return { kind: 'custom', from: from ?? '', to: to ?? '' };
  const range = Number(params.get('range'));
  return presetRange(isPreset(range) ? range : DEFAULT_PRESET, today);
}

/** Query string cho một khoảng; preset mặc định (30 ngày) → chuỗi rỗng cho URL gọn. */
export function statsSearch(range: StatsRange): string {
  if (range.kind === 'preset') {
    return range.days === DEFAULT_PRESET ? '' : `?range=${String(range.days)}`;
  }
  return `?${new URLSearchParams({ from: range.from, to: range.to }).toString()}`;
}
