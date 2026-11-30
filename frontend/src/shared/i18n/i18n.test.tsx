import { act, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi as vitest } from 'vitest';
import { RootLayout } from '@/app/layouts/RootLayout';
import { loginSchema } from '@/features/auth/schemas';
import { useAuthStore } from '@/shared/auth';
import { ErrorPanel } from '@/shared/components/status-panels';
import { formatDateTime, formatVnd } from '@/shared/lib/format';
import { resetAuthStore } from '@/test/auth';
import { renderRoutes } from '@/test/render';
import { formatMessage } from './format-message';
import { initI18n, translate, useI18nStore } from './i18n-store';
import { LanguageSwitcher } from './LanguageSwitcher';
import { LOCALE_STORAGE_KEY, readLocale } from './locale';
import { en } from './messages/en';
import { vi } from './messages/vi';
import type { Messages, Translate } from './types';
import { useT } from './use-t';

/** Intl dùng khoảng trắng không ngắt (U+00A0/U+202F) — chuẩn hoá để so sánh. */
const normalize = (s: string) => s.replace(/\s/gu, ' ');
const placeholders = (s: string) => [...s.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();
const html = document.documentElement;

beforeEach(() => {
  localStorage.clear();
});

afterEach(() => {
  vitest.restoreAllMocks();
});

describe('Từ điển: en đủ khoá của vi (nguồn)', () => {
  const viKeys = Object.keys(vi).sort();

  it('cùng tập khoá, không bản dịch rỗng', () => {
    expect(Object.keys(en).sort()).toEqual(viKeys);
    for (const key of viKeys) {
      expect(en[key as keyof Messages].trim(), key).not.toBe('');
    }
  });

  it('mỗi vế của bản dịch dùng đúng tham số {…} như tiếng Việt; vi không dùng "|" (số nhiều)', () => {
    for (const [key, source] of Object.entries(vi)) {
      expect(source, key).not.toContain('|');
      const branches = en[key as keyof Messages].split('|');
      expect(branches.length, key).toBeLessThanOrEqual(2);
      const expected = placeholders(source);
      // Mỗi vế chỉ dùng tham số có trong bản gốc; gộp các vế phải phủ đủ tham số của bản gốc.
      for (const branch of branches) {
        for (const name of placeholders(branch)) expect(expected, key).toContain(name);
      }
      const used = new Set(branches.flatMap(placeholders));
      expect([...used].sort(), key).toEqual([...new Set(expected)].sort());
    }
  });

  it('TypeScript bắt thiếu khoá, khoá lạ và thiếu tham số (kiểm lúc typecheck)', () => {
    const missingKey = (): Messages =>
      // @ts-expect-error — thiếu mọi khoá còn lại của vi
      ({ 'common.retry': 'Retry' });
    const t: Translate = translate;
    // @ts-expect-error — khoá không có trong từ điển
    const unknownKey = () => t('khong.ton.tai');
    // @ts-expect-error — 'pagination.page' bắt buộc tham số { page }
    const missingParam = () => t('pagination.page');
    // @ts-expect-error — sai tên tham số
    const wrongParam = () => t('pagination.page', { trang: 1 });
    // @ts-expect-error — khoá không có tham số thì không nhận params
    const extraParam = () => t('common.retry', { x: 1 });
    expect([missingKey, unknownKey, missingParam, wrongParam, extraParam]).toHaveLength(5);
    expect(t('pagination.page', { page: 2 })).toBe('Trang 2');
  });
});

describe('formatMessage — nội suy và số nhiều', () => {
  it('thay {name}; số và chuỗi; tham số thiếu giữ nguyên để dễ thấy', () => {
    expect(formatMessage('Đơn hàng #{code}: {status}', { code: 'AB12', status: 'Mới' }, 'vi')).toBe(
      'Đơn hàng #AB12: Mới',
    );
    expect(formatMessage('Trang {page}', { page: 3 }, 'vi')).toBe('Trang 3');
    expect(formatMessage('Xin chào {name}', {}, 'vi')).toBe('Xin chào {name}');
    expect(formatMessage('Không tham số', undefined, 'vi')).toBe('Không tham số');
  });

  it('giá trị chứa {…} không bị nội suy lần hai', () => {
    expect(formatMessage('Tìm “{search}”', { search: '{page}' }, 'vi')).toBe('Tìm “{page}”');
  });

  it('số nhiều kiểu trans_choice theo Intl.PluralRules của locale', () => {
    const template = '{count} item|{count} items';
    expect(formatMessage(template, { count: 1 }, 'en')).toBe('1 item');
    expect(formatMessage(template, { count: 0 }, 'en')).toBe('0 items');
    expect(formatMessage(template, { count: 5 }, 'en')).toBe('5 items');
    // Tiếng Việt: Intl coi mọi số là "other" → luôn vế sau.
    expect(formatMessage('{count} cái|{count} cái', { count: 1 }, 'vi')).toBe('1 cái');
  });

  it('dùng trên khoá thật của en', () => {
    expect(formatMessage(en['orders.itemCount'], { count: 1 }, 'en')).toBe('1 item');
    expect(formatMessage(en['orders.itemCount'], { count: 3 }, 'en')).toBe('3 items');
    expect(formatMessage(vi['orders.itemCount'], { count: 1 }, 'vi')).toBe('1 sản phẩm');
  });
});

describe('Định dạng tiền / ngày theo ngôn ngữ (luôn VND, giờ Việt Nam)', () => {
  it('formatVnd: vi "1.250.000 ₫", en "₫1,250,000"', () => {
    expect(normalize(formatVnd(1_250_000, 'vi'))).toBe('1.250.000 ₫');
    expect(normalize(formatVnd(1_250_000, 'en'))).toBe('₫1,250,000');
  });

  it('formatVnd không truyền locale → theo ngôn ngữ đang chọn', async () => {
    expect(normalize(formatVnd(149_000))).toBe('149.000 ₫');
    await act(() => useI18nStore.getState().setLocale('en'));
    expect(normalize(formatVnd(149_000))).toBe('₫149,000');
  });

  it('formatDateTime: giờ Việt Nam (UTC+7) ở cả hai ngôn ngữ', () => {
    const iso = '2026-11-15T07:30:00Z'; // 14:30 giờ Việt Nam
    expect(normalize(formatDateTime(iso, 'vi'))).toBe('14:30 15/11/2026');
    expect(normalize(formatDateTime(iso, 'en'))).toBe('11/15/2026, 02:30 PM');
  });
});

describe('Đổi ngôn ngữ: store, <html lang>, localStorage', () => {
  it('mặc định vi; chọn en → nạp từ điển, html lang=en, lưu; chọn lại vi → xoá khoá', async () => {
    expect(useI18nStore.getState().locale).toBe('vi');
    expect(translate('common.retry')).toBe('Thử lại');

    await act(() => useI18nStore.getState().setLocale('en'));
    expect(useI18nStore.getState().locale).toBe('en');
    expect(translate('common.retry')).toBe('Try again');
    expect(html.lang).toBe('en');
    expect(localStorage.getItem(LOCALE_STORAGE_KEY)).toBe('en');

    await act(() => useI18nStore.getState().setLocale('vi'));
    expect(html.lang).toBe('vi');
    expect(localStorage.getItem(LOCALE_STORAGE_KEY)).toBeNull();
  });

  it('bấm en rồi vi liền nhau → lựa chọn sau cùng thắng (chunk en về muộn không ghi đè)', async () => {
    const store = useI18nStore.getState();
    await act(async () => {
      const toEn = store.setLocale('en');
      const toVi = store.setLocale('vi');
      await Promise.all([toEn, toVi]);
    });
    expect(useI18nStore.getState().locale).toBe('vi');
    expect(html.lang).toBe('vi');
  });

  it('readLocale: chưa lưu / giá trị lạ / storage bị chặn → vi (không theo navigator.language)', () => {
    vitest.spyOn(navigator, 'language', 'get').mockReturnValue('en-US');
    expect(readLocale()).toBe('vi');
    localStorage.setItem(LOCALE_STORAGE_KEY, 'fr');
    expect(readLocale()).toBe('vi');
    localStorage.setItem(LOCALE_STORAGE_KEY, 'en');
    expect(readLocale()).toBe('en');
    vitest.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('SecurityError');
    });
    expect(readLocale()).toBe('vi');
  });

  it('storage ghi lỗi → vẫn đổi ngôn ngữ trong phiên, không ném lỗi', async () => {
    vitest.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('QuotaExceededError');
    });
    await act(() => useI18nStore.getState().setLocale('en'));
    expect(useI18nStore.getState().locale).toBe('en');
  });

  it('initI18n: đã lưu en → áp en trước khi render; chưa lưu → vi', async () => {
    localStorage.setItem(LOCALE_STORAGE_KEY, 'en');
    await initI18n();
    expect(useI18nStore.getState().locale).toBe('en');
    expect(html.lang).toBe('en');

    localStorage.clear();
    useI18nStore.setState({ locale: 'vi', messages: vi });
    html.lang = '';
    await initI18n();
    expect(useI18nStore.getState().locale).toBe('vi');
    expect(html.lang).toBe('vi');
  });

  it('thông báo Zod dịch lúc validate theo ngôn ngữ hiện tại', async () => {
    const issue = () =>
      loginSchema.safeParse({ email: '', password: '' }).error?.issues[0]?.message;
    expect(issue()).toBe('Vui lòng nhập email.');
    await act(() => useI18nStore.getState().setLocale('en'));
    expect(issue()).toBe('Please enter your email.');
  });
});

describe('LanguageSwitcher — UI đổi theo ngôn ngữ', () => {
  function Price() {
    const { t, locale } = useT();
    return <p>{t('cart.subtotalAnnounce', { amount: normalize(formatVnd(250_000, locale)) })}</p>;
  }

  it('select có nhãn, mỗi lựa chọn mang lang; chọn English → chữ, giá, html lang đổi; chọn lại tiếng Việt', async () => {
    const user = userEvent.setup();
    render(
      <>
        <LanguageSwitcher />
        <ErrorPanel title="x" onRetry={() => undefined} />
        <Price />
      </>,
    );

    const select = screen.getByRole('combobox', { name: 'Ngôn ngữ' });
    expect(select).toHaveValue('vi');
    expect(screen.getByRole('option', { name: 'English' })).toHaveAttribute('lang', 'en');
    expect(screen.getByRole('button', { name: 'Thử lại' })).toBeInTheDocument();
    expect(screen.getByText('Tạm tính 250.000 ₫')).toBeInTheDocument();

    await user.selectOptions(select, 'en');

    expect(await screen.findByRole('button', { name: 'Try again' })).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Language' })).toHaveValue('en');
    expect(screen.getByText('Subtotal ₫250,000')).toBeInTheDocument();
    expect(html.lang).toBe('en');

    await user.selectOptions(screen.getByRole('combobox', { name: 'Language' }), 'vi');
    expect(await screen.findByRole('button', { name: 'Thử lại' })).toBeInTheDocument();
    expect(html.lang).toBe('vi');
  });

  it('header (RootLayout) có bộ chọn ngôn ngữ, không có bộ chọn Sáng/Tối; đổi sang English cập nhật nav + skip link', async () => {
    resetAuthStore();
    useAuthStore.setState({ status: 'anonymous' });
    const user = userEvent.setup();
    renderRoutes([{ element: <RootLayout />, children: [{ index: true, element: <p>home</p> }] }]);

    expect(screen.getByRole('navigation', { name: 'Điều hướng chính' })).toBeInTheDocument();
    expect(screen.queryByRole('radiogroup')).not.toBeInTheDocument();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Ngôn ngữ' }), 'en');

    await waitFor(() => {
      expect(screen.getByRole('navigation', { name: 'Main navigation' })).toBeInTheDocument();
    });
    expect(screen.getByRole('link', { name: 'Skip to main content' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Sign in' })).toBeInTheDocument();
    resetAuthStore();
  });
});
