import { delay, http, HttpResponse } from 'msw';
import type {
  AddCartItemRequest,
  CartDto,
  CartItemDto,
  ProductDetailDto,
  UpdateCartItemRequest,
} from '@/shared/api/generated/model';

export const CART_URL = '/api/v1/cart';
export const CART_ITEMS_URL = '/api/v1/cart/items';
export const CART_ITEM_URL = '/api/v1/cart/items/:productId';

/** Một dòng giỏ dựng từ sản phẩm giả của catalog. */
export function cartLine(
  product: Pick<ProductDetailDto, 'id' | 'name' | 'price' | 'imageUrl'>,
  quantity: number,
  unavailable = false,
): CartItemDto {
  return {
    productId: product.id,
    name: product.name,
    unitPrice: product.price,
    imageUrl: product.imageUrl ?? null,
    quantity,
    lineTotal: product.price * quantity,
    unavailable,
  };
}

/** Tổng y như server: `totalQuantity` cộng mọi dòng, `subtotal` chỉ cộng dòng còn bán. */
export function cartOf(items: CartItemDto[]): CartDto {
  return {
    items,
    totalQuantity: items.reduce((sum, i) => sum + i.quantity, 0),
    subtotal: items.reduce((sum, i) => (i.unavailable ? sum : sum + i.lineTotal), 0),
    hasUnavailableItems: items.some((i) => i.unavailable),
  };
}

export interface CartRequest {
  method: 'GET' | 'POST' | 'PUT' | 'DELETE';
  productId?: string;
  quantity?: number;
}

export interface CartApi {
  handlers: ReturnType<typeof http.get>[];
  /** Mọi request tới API giỏ (theo thứ tự). */
  requests: CartRequest[];
  /** Giỏ hiện tại phía "server". */
  current: () => CartDto;
}

interface CartApiOptions {
  /** Sản phẩm thêm được (POST). Không có trong danh sách → 404 như sản phẩm ẩn/xoá. */
  catalog?: Pick<ProductDetailDto, 'id' | 'name' | 'price' | 'imageUrl'>[];
  latencyMs?: number;
}

function problem(status: number, title: string, code?: string) {
  return HttpResponse.json(
    { type: 'about:blank', title, status, ...(code ? { code } : {}) },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

/** Giả lập API giỏ (Redis) trong bộ nhớ: cộng dồn khi thêm, giới hạn 1–99, 404 khi dòng không có. */
export function cartApi(initial: CartItemDto[] = [], options: CartApiOptions = {}): CartApi {
  const { catalog = [], latencyMs = 0 } = options;
  let items = [...initial];
  const requests: CartRequest[] = [];
  const respond = async () => {
    if (latencyMs > 0) await delay(latencyMs);
    return HttpResponse.json(cartOf(items));
  };

  const handlers = [
    http.get(CART_URL, async () => {
      requests.push({ method: 'GET' });
      return respond();
    }),
    http.post(CART_ITEMS_URL, async ({ request }) => {
      const body = (await request.json()) as AddCartItemRequest;
      // Server mặc định số lượng 1 khi không gửi.
      const added = body.quantity ?? 1;
      requests.push({ method: 'POST', productId: body.productId, quantity: added });
      const product = catalog.find((p) => p.id === body.productId);
      if (!product) return problem(404, 'Không tìm thấy sản phẩm.', 'product.not_found');
      const existing = items.find((i) => i.productId === body.productId);
      const quantity = (existing?.quantity ?? 0) + added;
      if (quantity > 99) {
        return problem(409, 'Mỗi sản phẩm tối đa 99 cái trong giỏ.', 'cart.quantity_limit');
      }
      items = existing
        ? items.map((i) => (i === existing ? cartLine(product, quantity) : i))
        : [...items, cartLine(product, quantity)];
      return respond();
    }),
    http.put(CART_ITEM_URL, async ({ request, params }) => {
      const productId = String(params.productId);
      const body = (await request.json()) as UpdateCartItemRequest;
      requests.push({ method: 'PUT', productId, quantity: body.quantity });
      if (body.quantity < 1 || body.quantity > 99) {
        return problem(400, 'Số lượng không hợp lệ.');
      }
      if (!items.some((i) => i.productId === productId)) {
        return problem(404, 'Sản phẩm không có trong giỏ.', 'cart.item_not_found');
      }
      items = items.map((i) =>
        i.productId === productId
          ? { ...i, quantity: body.quantity, lineTotal: i.unitPrice * body.quantity }
          : i,
      );
      return respond();
    }),
    http.delete(CART_ITEM_URL, async ({ params }) => {
      const productId = String(params.productId);
      requests.push({ method: 'DELETE', productId });
      items = items.filter((i) => i.productId !== productId);
      return respond();
    }),
  ];

  return { handlers, requests, current: () => cartOf(items) };
}
