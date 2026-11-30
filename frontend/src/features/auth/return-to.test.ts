import { describe, expect, it } from 'vitest';
import { isSafeInternalPath, returnToFromState } from '@/features/auth/return-to';

describe('chống open redirect sau đăng nhập', () => {
  it.each(['/', '/orders', '/orders/42?tab=items#top', '/admin/products?page=2'])(
    'chấp nhận đường dẫn nội bộ %s',
    (path) => {
      expect(isSafeInternalPath(path)).toBe(true);
      expect(returnToFromState({ from: path })).toBe(path);
    },
  );

  it.each([
    'https://evil.example',
    '//evil.example/path',
    '/\\evil.example',
    'javascript:alert(1)',
    'orders',
    '/\t/evil.example',
    '',
  ])('từ chối %j → về trang chủ', (path) => {
    expect(isSafeInternalPath(path)).toBe(false);
    expect(returnToFromState({ from: path })).toBe('/');
  });

  it.each([undefined, null, 'chuoi', { from: 42 }, { from: { pathname: '/orders' } }])(
    'state không đúng kiểu %j → về trang chủ',
    (state) => {
      expect(returnToFromState(state)).toBe('/');
    },
  );

  it('không quay lại chính màn đăng nhập/đăng ký', () => {
    expect(returnToFromState({ from: '/login' })).toBe('/');
    expect(returnToFromState({ from: '/register?x=1' })).toBe('/');
  });
});
