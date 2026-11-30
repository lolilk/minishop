import { useMutation, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { toast } from 'sonner';
import { addCartItem, removeCartItem, updateCartItem } from '@/shared/api/generated';
import type { CartDto } from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { translate } from '@/shared/i18n';
import { qk } from '@/shared/lib/query-keys';
import { cartErrorMessage, type CartAction } from '@/features/cart/cart-errors';
import {
  addLine,
  removeLine,
  setLineQuantity,
  type CartProductInfo,
} from '@/features/cart/cart-model';

/** Mọi mutation giỏ có key bắt đầu bằng `['cart']` để đếm được số mutation giỏ đang chạy. */
export const CART_MUTATION_KEY = ['cart'] as const;

/**
 * Cùng `scope` → TanStack Query chạy các mutation giỏ NỐI TIẾP (request sau chờ request trước xong).
 * Bấm "+" ba lần nhanh: ba PUT đi lần lượt, server không thể nhận 4 trước 3.
 * Lưu ý: `onMutate` (vẽ trước) vẫn chạy ngay, chỉ request là xếp hàng.
 */
const CART_SCOPE = { id: 'cart' };

interface CartMutationContext {
  /** Giỏ trong cache ngay trước khi vẽ trước — dùng để rollback khi lỗi. */
  previous: CartDto | undefined;
}

/** Mutation này có phải mutation giỏ cuối cùng còn đang chạy không (tính cả chính nó). */
function isLastCartMutation(queryClient: QueryClient): boolean {
  return queryClient.isMutating({ mutationKey: CART_MUTATION_KEY }) <= 1;
}

/** Phiên đã kết thúc (401 → refresh hỏng → `queryClient.clear()`): không ghi lại dữ liệu giỏ của người cũ. */
function sessionActive(): boolean {
  return useAuthStore.getState().status === 'authenticated';
}

interface CartMutationConfig<TVariables> {
  action: CartAction;
  request: (variables: TVariables) => Promise<CartDto>;
  /** Giỏ dự đoán sau thao tác (optimistic update). */
  predict: (cart: CartDto, variables: TVariables) => CartDto;
  onSuccess?: (cart: CartDto, variables: TVariables) => void;
}

/**
 * Khung chung cho mọi thao tác giỏ — optimistic update có rollback:
 * 1. `onMutate`: huỷ GET giỏ đang chạy (để nó không ghi đè bản vẽ trước), chụp giỏ hiện tại, ghi giỏ dự đoán.
 * 2. Thành công: server trả cả `CartDto` → ghi thẳng vào cache (nếu không còn mutation giỏ nào khác chạy).
 * 3. Lỗi: trả cache về bản đã chụp (rollback) + toast.
 * 4. Cuối cùng: `invalidateQueries(qk.cart)` để đồng bộ với server.
 * Có nhiều mutation chồng nhau thì chỉ mutation CUỐI ghi cache/rollback/invalidate — mutation giữa chừng
 * mà ghi response của nó sẽ xoá mất bản vẽ trước của mutation sau.
 */
function useCartMutation<TVariables>({
  action,
  request,
  predict,
  onSuccess,
}: CartMutationConfig<TVariables>) {
  const queryClient = useQueryClient();
  return useMutation<CartDto, unknown, TVariables, CartMutationContext>({
    mutationKey: [...CART_MUTATION_KEY, action],
    scope: CART_SCOPE,
    mutationFn: request,
    onMutate: async (variables) => {
      await queryClient.cancelQueries({ queryKey: qk.cart });
      const previous = queryClient.getQueryData<CartDto>(qk.cart);
      // Giỏ chưa tải (vd. vừa đăng nhập) → không đoán được tổng; chờ response của server.
      if (previous) queryClient.setQueryData<CartDto>(qk.cart, predict(previous, variables));
      return { previous };
    },
    onSuccess: (cart, variables) => {
      if (sessionActive() && isLastCartMutation(queryClient)) {
        queryClient.setQueryData<CartDto>(qk.cart, cart);
      }
      onSuccess?.(cart, variables);
    },
    onError: (error, _variables, context) => {
      if (context?.previous && sessionActive() && isLastCartMutation(queryClient)) {
        queryClient.setQueryData<CartDto>(qk.cart, context.previous);
      }
      toast.error(cartErrorMessage(error, action));
    },
    onSettled: () => {
      if (sessionActive() && isLastCartMutation(queryClient)) {
        void queryClient.invalidateQueries({ queryKey: qk.cart });
      }
    },
  });
}

export interface AddToCartVariables {
  product: CartProductInfo;
  quantity: number;
}

/** "Thêm vào giỏ" (cộng dồn) — badge trên header đổi ngay, không chờ server. */
export function useAddToCart() {
  return useCartMutation<AddToCartVariables>({
    action: 'add',
    request: ({ product, quantity }) => addCartItem({ productId: product.id, quantity }),
    predict: (cart, { product, quantity }) => addLine(cart, product, quantity),
    onSuccess: (_cart, { product }) => {
      toast.success(translate('cart.added', { name: product.name }));
    },
  });
}

export interface UpdateCartItemVariables {
  productId: string;
  quantity: number;
}

/** Đặt số lượng tuyệt đối cho một dòng (1–99). */
export function useUpdateCartItem() {
  return useCartMutation<UpdateCartItemVariables>({
    action: 'update',
    request: ({ productId, quantity }) => updateCartItem(productId, { quantity }),
    predict: (cart, { productId, quantity }) => setLineQuantity(cart, productId, quantity),
  });
}

export interface RemoveCartItemVariables {
  productId: string;
}

/** Bỏ một dòng khỏi giỏ. */
export function useRemoveCartItem() {
  return useCartMutation<RemoveCartItemVariables>({
    action: 'remove',
    request: ({ productId }) => removeCartItem(productId),
    predict: (cart, { productId }) => removeLine(cart, productId),
  });
}
