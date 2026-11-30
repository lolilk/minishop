import { describe, expect, it } from 'vitest';
import { MAX_IMAGE_BYTES, validateImageFile } from '@/features/admin/products/image-file';
import { parsePrice, productSchema } from '@/features/admin/products/schemas';

describe('parsePrice', () => {
  it.each([
    ['250000', 250_000],
    ['250.000', 250_000],
    ['1.250.000', 1_250_000],
    [' 99 000 ', 99_000],
    ['250.000 ₫', 250_000],
    ['0', 0],
  ])('%s → %d', (raw, expected) => {
    expect(parsePrice(raw)).toBe(expected);
  });

  it.each(['', '12,5', '12.5', '250.00', '1.2345', '-5', 'abc', '1e6', '9'.repeat(20)])(
    '%s → không hợp lệ',
    (raw) => {
      expect(parsePrice(raw)).toBeUndefined();
    },
  );
});

describe('productSchema', () => {
  const valid = {
    name: ' Áo ',
    description: '  ',
    price: '1.000',
    categoryId: 'x',
    isVisible: true,
  };

  it('trim tên/mô tả, đổi giá thành số đồng', () => {
    expect(productSchema.parse(valid)).toEqual({
      name: 'Áo',
      description: '',
      price: 1000,
      categoryId: 'x',
      isVisible: true,
    });
  });

  it('giới hạn khớp backend: tên 200, mô tả 2000, giá ≤ 1 tỷ', () => {
    expect(productSchema.safeParse({ ...valid, name: 'a'.repeat(200) }).success).toBe(true);
    expect(productSchema.safeParse({ ...valid, name: 'a'.repeat(201) }).success).toBe(false);
    expect(productSchema.safeParse({ ...valid, description: 'a'.repeat(2001) }).success).toBe(
      false,
    );
    expect(productSchema.safeParse({ ...valid, price: '1.000.000.000' }).success).toBe(true);
    expect(productSchema.safeParse({ ...valid, price: '1000000001' }).success).toBe(false);
  });
});

describe('validateImageFile', () => {
  const file = (type: string, size = 10, name = 'a.png') =>
    new File([new Uint8Array(size)], name, { type });

  it('nhận JPEG/PNG/WebP ≤ 2 MB', () => {
    expect(validateImageFile(file('image/jpeg'))).toBeUndefined();
    expect(validateImageFile(file('image/png', MAX_IMAGE_BYTES))).toBeUndefined();
    expect(validateImageFile(file('image/webp'))).toBeUndefined();
    expect(validateImageFile(file('', 10, 'khong-mime.webp'))).toBeUndefined();
  });

  it('từ chối loại khác, file rỗng, quá 2 MB', () => {
    expect(validateImageFile(file('image/svg+xml'))).toBe('Chỉ nhận ảnh JPEG, PNG hoặc WebP.');
    expect(validateImageFile(file('', 10, 'virus.exe'))).toBe('Chỉ nhận ảnh JPEG, PNG hoặc WebP.');
    expect(validateImageFile(file('image/png', 0))).toBe('File ảnh rỗng.');
    expect(validateImageFile(file('image/png', MAX_IMAGE_BYTES + 1))).toBe('Ảnh tối đa 2 MB.');
  });
});
