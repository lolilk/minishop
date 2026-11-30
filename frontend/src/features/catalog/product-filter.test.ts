import { describe, expect, it } from 'vitest';
import {
  parseProductFilter,
  toListProductsParams,
  toSearchParams,
} from '@/features/catalog/product-filter';

const CAT = 'aaaaaaaa-0000-4000-8000-000000000001';
const parse = (query: string) => parseProductFilter(new URLSearchParams(query));

describe('parseProductFilter / toSearchParams', () => {
  it('URL rỗng → mặc định page 1, sort newest', () => {
    expect(parse('')).toEqual({ page: 1, sort: 'newest' });
  });

  it('đọc đủ tham số hợp lệ; search được trim; categoryId về chữ thường', () => {
    expect(
      parse(`page=3&categoryId=${CAT.toUpperCase()}&search=%20%C3%A1o%20&sort=name_asc`),
    ).toEqual({
      page: 3,
      categoryId: CAT,
      search: 'áo',
      sort: 'name_asc',
    });
  });

  it.each([
    ['page=0', { page: 1 }],
    ['page=10001', { page: 1 }],
    ['page=1.5', { page: 1 }],
    ['page=abc', { page: 1 }],
    ['page=10000', { page: 10000 }],
    ['sort=PRICE_ASC', { sort: 'newest' }],
    ['sort=;drop', { sort: 'newest' }],
    ['categoryId=123', {}],
    ['categoryId=00000000-0000-0000-0000-000000000000', {}],
    ['search=%20%20', {}],
  ])('giá trị không hợp lệ "%s" → bỏ qua / mặc định', (query, expected) => {
    const filter = parse(query);
    expect(filter).toMatchObject(expected);
    expect(filter.categoryId).toBeUndefined();
    expect(filter.search).toBeUndefined();
  });

  it('search dài hơn 100 ký tự → cắt còn 100 (server trả 400 nếu dài hơn)', () => {
    expect(parse(`search=${'x'.repeat(150)}`).search).toHaveLength(100);
  });

  it('ghi URL gọn: bỏ giá trị mặc định; parse(toSearchParams(f)) = f', () => {
    const filter = { page: 2, categoryId: CAT, search: 'quần jean', sort: 'price_desc' } as const;
    const params = toSearchParams(filter);
    expect(params.toString()).toBe(
      `categoryId=${CAT}&search=qu%E1%BA%A7n+jean&sort=price_desc&page=2`,
    );
    expect(parseProductFilter(params)).toEqual(filter);
    expect(toSearchParams({ page: 1, sort: 'newest' }).toString()).toBe('');
  });

  it('tham số API luôn có page, pageSize 12, sort; chỉ thêm categoryId/search khi có', () => {
    expect(toListProductsParams({ page: 1, sort: 'newest' })).toEqual({
      page: 1,
      pageSize: 12,
      sort: 'newest',
    });
  });
});
