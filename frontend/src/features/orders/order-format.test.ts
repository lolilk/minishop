import { describe, expect, it } from 'vitest';
import { shortOrderId } from '@/features/orders/order-format';

/** Sinh UUIDv7 (RFC 9562) như `Guid.CreateVersion7`: 48 bit timestamp ms + version + bit ngẫu nhiên. */
function uuidv7(unixMs: number): string {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  let ts = unixMs;
  for (let i = 5; i >= 0; i -= 1) {
    bytes[i] = ts % 256;
    ts = Math.floor(ts / 256);
  }
  bytes[6] = ((bytes[6] ?? 0) & 0x0f) | 0x70;
  bytes[8] = ((bytes[8] ?? 0) & 0x3f) | 0x80;
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

describe('shortOrderId', () => {
  it('lấy 8 hex cuối (phần ngẫu nhiên), viết hoa', () => {
    expect(shortOrderId('0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b')).toBe('2E3F4A5B');
  });

  it('hai UUIDv7 sinh cách nhau < 1s cho ra mã khác nhau', () => {
    // Mốc chia hết cho 65 536 ms → 8 hex đầu (32 bit cao của timestamp) chắc chắn trùng nhau.
    const base = 65_536 * 27_000_000;
    const a = uuidv7(base);
    const b = uuidv7(base + 500);

    expect(a.slice(0, 8)).toBe(b.slice(0, 8));
    expect(shortOrderId(a)).toMatch(/^[0-9A-F]{8}$/);
    expect(shortOrderId(a)).not.toBe(shortOrderId(b));
  });
});
