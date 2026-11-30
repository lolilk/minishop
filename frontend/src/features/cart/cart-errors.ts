import { problemCode, problemMessage, problemStatus } from '@/shared/api/problem';
import { MAX_QUANTITY } from '@/features/cart/cart-model';
import { translate } from '@/shared/i18n';

export type CartAction = 'add' | 'update' | 'remove';

export const CART_UNAVAILABLE_CODE = 'cart.unavailable';

/** Giỏ không dùng được vì Redis hỏng (503 `cart.unavailable`). */
export function isCartUnavailable(error: unknown): boolean {
  return problemStatus(error) === 503 || problemCode(error) === CART_UNAVAILABLE_CODE;
}

/**
 * Câu báo lỗi (toast) cho thao tác giỏ, theo ngôn ngữ đang chọn. Không bao giờ hiện `error.message` thô.
 * - 409 `cart.quantity_limit` / `cart.line_limit`: câu tiếng Việt cụ thể của server (`detail`/`title`).
 * - 404 khi thêm: sản phẩm không có / đang ẩn / đã xoá; khi sửa: dòng không còn trong giỏ.
 */
export function cartErrorMessage(error: unknown, action: CartAction): string {
  const status = problemStatus(error);
  if (isCartUnavailable(error)) return translate('cart.error.unavailable');
  if (status === 409) {
    return (
      problemMessage(error) ??
      (problemCode(error) === 'cart.line_limit'
        ? translate('cart.error.lineLimit')
        : translate('cart.error.quantityLimit', { max: MAX_QUANTITY }))
    );
  }
  if (status === 404) {
    return action === 'add'
      ? translate('cart.error.productGone')
      : translate('cart.error.lineGone');
  }
  if (status === 400) return translate('cart.error.quantityRange', { max: MAX_QUANTITY });
  if (status === 403) return translate('cart.error.forbidden');
  return translate(`cart.error.${action}`);
}
