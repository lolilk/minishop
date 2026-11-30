import { describe, expect, it } from 'vitest';
import { adminPageSearch, parseAdminPage } from '@/features/admin/admin-paging';

describe('parseAdminPage', () => {
  it.each([
    ['', 1],
    ['?page=3', 3],
    ['?page=10000', 10000],
    ['?page=10001', 1],
    ['?page=0', 1],
    ['?page=-2', 1],
    ['?page=2.5', 1],
    ['?page=abc', 1],
  ])('%s → %d', (search, expected) => {
    expect(parseAdminPage(new URLSearchParams(search))).toBe(expected);
  });

  it('trang 1 không ghi lên URL', () => {
    expect(adminPageSearch(1)).toBe('');
    expect(adminPageSearch(4)).toBe('?page=4');
  });
});
