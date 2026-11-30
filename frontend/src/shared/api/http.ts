import axios, {
  type AxiosError,
  type AxiosRequestConfig,
  type InternalAxiosRequestConfig,
} from 'axios';
import type { AuthTokenResponse } from '@/shared/api/generated/model';
import { broadcastAuthMessage } from '@/shared/auth/auth-channel';
import { useAuthStore } from '@/shared/auth/auth-store';
import { withRefreshLock } from '@/shared/auth/refresh-lock';

export const REFRESH_URL = '/api/v1/auth/refresh';

/**
 * Endpoint xác thực: 401 từ các endpoint này là kết quả nghiệp vụ (sai mật khẩu, refresh hết hạn…),
 * interceptor KHÔNG refresh rồi gửi lại — tránh vòng lặp refresh vô hạn.
 */
const AUTH_PATHS = new Set([
  '/api/v1/auth/login',
  '/api/v1/auth/register',
  REFRESH_URL,
  '/api/v1/auth/logout',
]);

/**
 * Axios instance dùng chung. URL do orval sinh đã có tiền tố `/api/v1`, nên không đặt `baseURL`
 * (dev: proxy Vite; prod: nginx cùng origin). `withCredentials` để trình duyệt gửi cookie refresh.
 */
export const http = axios.create({ withCredentials: true });

type RetriableConfig = InternalAxiosRequestConfig & { _retried?: boolean };

function isAuthPath(url: string | undefined): boolean {
  if (url === undefined) return false;
  const path = new URL(url, 'http://localhost').pathname;
  return AUTH_PATHS.has(path);
}

function bearer(token: string): string {
  return `Bearer ${token}`;
}

let refreshPromise: Promise<string> | null = null;

/**
 * Gọi POST /auth/refresh, lưu phiên mới và trả access token mới.
 *
 * - **Single-flight trong tab:** mọi lời gọi trong lúc đang refresh dùng chung 1 promise.
 * - **Giữa các tab:** bọc trong Web Locks để không có 2 request refresh song song cùng cookie.
 */
export function refreshAccessToken(): Promise<string> {
  refreshPromise ??= withRefreshLock(async () => {
    const response = await http.post<AuthTokenResponse>(REFRESH_URL);
    useAuthStore.getState().setSession(response.data);
    return response.data.accessToken;
  }).finally(() => {
    refreshPromise = null;
  });
  return refreshPromise;
}

/**
 * Kết thúc phiên ở tab này: xoá token + user khỏi bộ nhớ. Nếu trước đó đang đăng nhập thì báo
 * các tab khác đăng xuất theo (cookie refresh dùng chung nên phiên ở tab khác cũng đã hết).
 */
export function endSession(): void {
  const wasAuthenticated = useAuthStore.getState().status === 'authenticated';
  useAuthStore.getState().clear();
  if (wasAuthenticated) broadcastAuthMessage({ type: 'logout' });
}

/** Refresh bị server từ chối (cookie hết hạn/thu hồi/reuse) — khác lỗi mạng hay 5xx tạm thời. */
function isRefreshRejected(error: unknown): boolean {
  if (!axios.isAxiosError(error)) return false;
  const status = error.response?.status;
  return status === 401 || status === 403;
}

http.interceptors.request.use((config) => {
  const token = useAuthStore.getState().accessToken;
  if (token && !config.headers.has('Authorization')) {
    config.headers.set('Authorization', bearer(token));
  }
  return config;
});

http.interceptors.response.use(undefined, async (error: unknown) => {
  if (!axios.isAxiosError(error) || error.response?.status !== 401) throw error;
  const config = error.config as RetriableConfig | undefined;
  // Mỗi request chỉ được thử lại 1 lần; 401 từ chính endpoint auth thì trả thẳng cho caller.
  if (!config || config._retried === true || isAuthPath(config.url)) throw error;
  config._retried = true;

  // Request gửi bằng token cũ nhưng trong lúc chờ đã có token mới (refresh khác vừa xong) → khỏi refresh.
  const current = useAuthStore.getState().accessToken;
  const sent = config.headers.get('Authorization');
  let token: string;
  if (current !== null && sent !== bearer(current)) {
    token = current;
  } else {
    try {
      token = await refreshAccessToken();
    } catch (refreshError) {
      if (isRefreshRejected(refreshError)) endSession();
      throw error;
    }
  }

  config.headers.set('Authorization', bearer(token));
  return http.request(config);
});

/**
 * Mutator cho orval: mọi hàm/hook sinh ra đi qua `http` (có interceptor) và trả thẳng `data`.
 */
export function httpClient<T>(
  config: AxiosRequestConfig,
  options?: AxiosRequestConfig,
): Promise<T> {
  return http.request<T>({ ...config, ...options }).then((response) => response.data);
}

/** Kiểu lỗi cho hook orval sinh ra (`useLogin().error` là `AxiosError<ProblemDetails…>`). */
export type ErrorType<E> = AxiosError<E>;
/** Kiểu body cho hook orval sinh ra. */
export type BodyType<B> = B;
