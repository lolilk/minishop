import { describe, expect, it } from 'vitest';
import {
  formatCalendarDate,
  formatCompactNumber,
  formatNumber,
  formatVnd,
} from '@/shared/lib/format';

/** Intl dùng khoảng trắng không ngắt (U+00A0) trước ký hiệu ₫ — chuẩn hoá để so sánh. */
const normalize = (s: string) => s.replace(/\s/gu, ' ');

describe('formatVnd', () => {
  it.each([
    [1_250_000, '1.250.000 ₫'],
    [149_000, '149.000 ₫'],
    [0, '0 ₫'],
  ])('%d → %s', (amount, expected) => {
    expect(normalize(formatVnd(amount))).toBe(expected);
  });
});

describe('formatCalendarDate — ngày lịch yyyy-MM-dd không lệch múi giờ', () => {
  it.each([
    ['vi', 'short', '26/11'],
    ['vi', 'medium', '26/11/2026'],
    ['en', 'short', '11/26'],
    ['en', 'medium', '11/26/2026'],
  ] as const)('%s %s → %s', (locale, style, expected) => {
    expect(formatCalendarDate('2026-11-26', style, locale)).toBe(expected);
  });

  it('ngày dài có thứ; chuỗi sai dạng trả nguyên văn', () => {
    expect(formatCalendarDate('2026-11-26', 'long', 'en')).toBe('Thu, 11/26/2026');
    expect(formatCalendarDate('abc', 'medium', 'vi')).toBe('abc');
  });
});

describe('formatNumber / formatCompactNumber', () => {
  it('phân nhóm và rút gọn theo ngôn ngữ', () => {
    expect(formatNumber(1234, 'vi')).toBe('1.234');
    expect(formatNumber(1234, 'en')).toBe('1,234');
    expect(normalize(formatCompactNumber(1_200_000, 'en'))).toBe('1.2M');
    expect(formatCompactNumber(0, 'vi')).toBe('0');
  });
});
