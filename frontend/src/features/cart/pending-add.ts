import { create } from 'zustand';
import type { CartProductInfo } from '@/features/cart/cart-model';

/** Ý định "thêm vào giỏ" của khách chưa đăng nhập, chờ thực hiện ngay sau khi đăng nhập xong. */
export interface PendingCartAdd {
  product: CartProductInfo;
  quantity: number;
  /** Trang khách đang đứng khi bấm (cũng là trang quay lại sau đăng nhập). */
  returnTo: string;
  createdAt: number;
}

/** Quá thời gian này (vd. bỏ dở đăng nhập rồi quay lại sau) thì bỏ ý định, không tự thêm. */
export const PENDING_CART_ADD_TTL_MS = 10 * 60_000;

interface PendingCartAddState {
  pending: PendingCartAdd | null;
  remember: (pending: Omit<PendingCartAdd, 'createdAt'>) => void;
  /** Lấy ra và xoá luôn (đọc + xoá một bước → chạy hai lần, vd. StrictMode, cũng chỉ thêm một lần). */
  take: () => PendingCartAdd | null;
  forget: () => void;
}

/**
 * Trạng thái UI thuần (không phải dữ liệu server) nên dùng Zustand, chỉ trong bộ nhớ:
 * F5 / đóng tab là mất — đúng ý, không tự thêm giỏ "bất ngờ" về sau.
 */
export const usePendingCartAddStore = create<PendingCartAddState>()((set, get) => ({
  pending: null,
  remember: (pending) => {
    set({ pending: { ...pending, createdAt: Date.now() } });
  },
  take: () => {
    const { pending } = get();
    if (pending) set({ pending: null });
    return pending;
  },
  forget: () => {
    if (get().pending) set({ pending: null });
  },
}));

export function isPendingCartAddFresh(pending: PendingCartAdd, now = Date.now()): boolean {
  return now - pending.createdAt <= PENDING_CART_ADD_TTL_MS;
}
