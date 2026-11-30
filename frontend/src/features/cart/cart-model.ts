import type { CartDto, CartItemDto } from '@/shared/api/generated/model';

/** Giới hạn số lượng một dòng — khớp `CartRules.MaxQuantityPerLine` và validator 1–99 của backend. */
export const MIN_QUANTITY = 1;
export const MAX_QUANTITY = 99;

/** Thông tin sản phẩm cần để vẽ trước (optimistic) một dòng giỏ mới. `ProductSummaryDto`/`ProductDetailDto` đều khớp. */
export interface CartProductInfo {
  id: string;
  name: string;
  price: number;
  imageUrl?: string | null;
}

export const EMPTY_CART: CartDto = {
  items: [],
  totalQuantity: 0,
  subtotal: 0,
  hasUnavailableItems: false,
};

/**
 * Tính lại tổng y như server (`CartView`): `totalQuantity` cộng MỌI dòng (badge),
 * `subtotal` CHỈ cộng dòng còn bán, `hasUnavailableItems` khi còn dòng ngừng bán.
 */
function withTotals(items: CartItemDto[]): CartDto {
  return {
    items,
    totalQuantity: items.reduce((sum, item) => sum + item.quantity, 0),
    subtotal: items.reduce((sum, item) => (item.unavailable ? sum : sum + item.lineTotal), 0),
    hasUnavailableItems: items.some((item) => item.unavailable),
  };
}

/** Bản dự đoán của `POST /cart/items`: cộng dồn vào dòng có sẵn, chưa có thì thêm dòng mới ở cuối. */
export function addLine(cart: CartDto, product: CartProductInfo, quantity: number): CartDto {
  const existing = cart.items.find((item) => item.productId === product.id);
  if (existing) {
    return setLineQuantity(cart, product.id, existing.quantity + quantity);
  }
  const line: CartItemDto = {
    productId: product.id,
    name: product.name,
    unitPrice: product.price,
    ...(product.imageUrl ? { imageUrl: product.imageUrl } : {}),
    quantity,
    lineTotal: product.price * quantity,
    unavailable: false,
  };
  return withTotals([...cart.items, line]);
}

/** Bản dự đoán của `PUT /cart/items/{productId}`: đặt số lượng tuyệt đối. */
export function setLineQuantity(cart: CartDto, productId: string, quantity: number): CartDto {
  return withTotals(
    cart.items.map((item) =>
      item.productId === productId
        ? { ...item, quantity, lineTotal: item.unitPrice * quantity }
        : item,
    ),
  );
}

/** Bản dự đoán của `DELETE /cart/items/{productId}`. */
export function removeLine(cart: CartDto, productId: string): CartDto {
  return withTotals(cart.items.filter((item) => item.productId !== productId));
}

/** Ép số lượng vào khoảng 1–99. */
export function clampQuantity(quantity: number): number {
  return Math.min(MAX_QUANTITY, Math.max(MIN_QUANTITY, Math.trunc(quantity)));
}

/** Đọc ô số lượng: chỉ chấp nhận chữ số; rỗng / không phải số → `undefined` (giữ số cũ). */
export function parseQuantity(raw: string): number | undefined {
  const text = raw.trim();
  if (!/^\d{1,3}$/u.test(text)) return undefined;
  return Number(text);
}
