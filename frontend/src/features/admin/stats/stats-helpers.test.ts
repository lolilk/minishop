import { describe, expect, it } from 'vitest';
import { axisScale, labelEvery, niceStep } from '@/features/admin/stats/chart-scale';
import {
  addDays,
  dayCount,
  isStatsDate,
  parseStatsRange,
  statsSearch,
  todayInShop,
} from '@/features/admin/stats/date-range';
import { statsParams } from '@/features/admin/stats/queries';
import { statsRangeSchema } from '@/features/admin/stats/schemas';

describe('Ngày lịch (không lệch múi giờ)', () => {
  it.each([
    ['2026-03-01', -1, '2026-02-28'],
    ['2024-03-01', -1, '2024-02-29'],
    ['2026-12-31', 1, '2027-01-01'],
    ['2026-11-26', -29, '2026-10-28'],
  ])('%s %+d ngày → %s', (from, days, expected) => {
    expect(addDays(from, days)).toBe(expected);
  });

  it('dayCount tính cả hai đầu', () => {
    expect(dayCount('2026-11-26', '2026-11-26')).toBe(1);
    expect(dayCount('2026-11-01', '2026-11-30')).toBe(30);
    expect(dayCount('2026-11-30', '2026-11-01')).toBe(-28);
  });

  it('isStatsDate: đúng dạng, có thật, trong biên server', () => {
    expect(isStatsDate('2026-11-26')).toBe(true);
    expect(isStatsDate('2026-02-30')).toBe(false);
    expect(isStatsDate('26/11/2026')).toBe(false);
    expect(isStatsDate('1999-12-31')).toBe(false);
    expect(isStatsDate('9999-01-01')).toBe(false);
  });

  it('hôm nay theo giờ Việt Nam: 17:30 UTC ngày 25 đã là ngày 26 ở shop', () => {
    expect(todayInShop(new Date('2026-11-25T17:30:00Z'))).toBe('2026-11-26');
    expect(todayInShop(new Date('2026-11-25T16:59:00Z'))).toBe('2026-11-25');
  });
});

describe('Khoảng trên URL', () => {
  const today = '2026-11-26';
  const parse = (search: string) => parseStatsRange(new URLSearchParams(search), today);

  it('không có gì → 30 ngày gần nhất (khớp mặc định server)', () => {
    expect(parse('')).toEqual({ kind: 'preset', days: 30, from: '2026-10-28', to: today });
    expect(parse('?range=abc')).toMatchObject({ kind: 'preset', days: 30 });
  });

  it('range=7|90 → preset tương đối theo hôm nay', () => {
    expect(parse('?range=7')).toEqual({ kind: 'preset', days: 7, from: '2026-11-20', to: today });
    expect(parse('?range=90')).toMatchObject({ from: '2026-08-29', to: today });
  });

  it('from/to giữ nguyên văn (server kiểm tra), ưu tiên hơn range', () => {
    expect(parse('?range=7&from=2026-11-20&to=2026-11-01')).toEqual({
      kind: 'custom',
      from: '2026-11-20',
      to: '2026-11-01',
    });
    expect(statsParams(parse('?from=2026-11-01'))).toEqual({ from: '2026-11-01' });
  });

  it('statsSearch: preset 30 → URL gọn; round-trip giữ khoảng', () => {
    expect(statsSearch(parse(''))).toBe('');
    expect(statsSearch(parse('?range=7'))).toBe('?range=7');
    const custom = parse('?from=2026-11-01&to=2026-11-05');
    expect(parse(statsSearch(custom))).toEqual(custom);
  });
});

describe('Schema khoảng tuỳ chọn (khớp validator backend)', () => {
  const issues = (from: string, to: string) => {
    const result = statsRangeSchema.safeParse({ from, to });
    return result.success ? [] : result.error.issues.map((i) => [i.path.join('.'), i.message]);
  };

  it('hợp lệ: 1 ngày và đúng 90 ngày', () => {
    expect(issues('2026-11-26', '2026-11-26')).toEqual([]);
    expect(issues('2026-08-29', '2026-11-26')).toEqual([]);
  });

  it('from > to → lỗi ở from; 91 ngày → lỗi ở to; trống → từng ô', () => {
    expect(issues('2026-11-20', '2026-11-01')).toEqual([
      ['from', 'Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.'],
    ]);
    expect(issues('2026-08-28', '2026-11-26')).toEqual([['to', 'Khoảng thống kê tối đa 90 ngày.']]);
    expect(issues('', '')).toEqual([
      ['from', 'Chọn ngày bắt đầu.'],
      ['to', 'Chọn ngày kết thúc.'],
    ]);
  });
});

describe('Thang trục biểu đồ', () => {
  it.each([
    [0, 1],
    [0.3, 0.5],
    [7, 10],
    [12, 20],
    [240_000, 250_000],
    [3_100_000, 5_000_000],
  ])('niceStep(%d) = %d', (raw, expected) => {
    expect(niceStep(raw)).toBe(expected);
  });

  it('số đơn: bước nguyên ≥ 1, đỉnh trục ≥ giá trị lớn nhất', () => {
    expect(axisScale(0, true)).toEqual({ max: 4, ticks: [0, 1, 2, 3, 4] });
    expect(axisScale(3, true)).toEqual({ max: 4, ticks: [0, 1, 2, 3, 4] });
    expect(axisScale(9, true)).toEqual({ max: 12, ticks: [0, 3, 6, 9, 12] }); // 2,5 → làm tròn lên 3
    expect(axisScale(30, true)).toEqual({ max: 40, ticks: [0, 10, 20, 30, 40] });
  });

  it('doanh thu: 4 khoảng như trục số đơn (chung đường lưới)', () => {
    const scale = axisScale(1_250_000, false);
    expect(scale.ticks).toHaveLength(5);
    expect(scale.max).toBeGreaterThanOrEqual(1_250_000);
    expect(scale.max).toBe(2_000_000);
  });

  it('nhãn ngày thưa ra khi nhiều ngày trên khung hẹp', () => {
    expect(labelEvery(7, 544)).toBe(1);
    expect(labelEvery(90, 544)).toBe(9);
    expect(labelEvery(90, 0)).toBe(90);
  });
});
