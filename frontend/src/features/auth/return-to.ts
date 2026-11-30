/** State của router khi chuyển sang /login hoặc /register. */
export interface AuthRedirectState {
  /** Đường dẫn nội bộ cần quay lại sau khi đăng nhập (pathname + search + hash). */
  from?: string;
  /** Email điền sẵn (sau khi đăng ký thành công). */
  email?: string;
}

/**
 * Chỉ chấp nhận đường dẫn NỘI BỘ để chống open redirect: bắt đầu bằng đúng một `/`,
 * không phải `//host` hay `/\host` (trình duyệt hiểu là URL tuyệt đối khác origin), không ký tự điều khiển.
 */
export function isSafeInternalPath(path: string): boolean {
  if (!path.startsWith('/') || path.startsWith('//') || path.startsWith('/\\')) return false;
  // eslint-disable-next-line no-control-regex -- cố ý chặn ký tự điều khiển (tab/xuống dòng bị trình duyệt bỏ qua)
  if (/[\u0000-\u001f\u007f]/.test(path)) return false;
  // Kiểm chứng lần cuối: phân giải với một origin giả, origin không đổi thì là đường dẫn nội bộ.
  const base = 'http://minishop.invalid';
  try {
    return new URL(path, base).origin === base;
  } catch {
    return false;
  }
}

/** `location.state` đến từ lịch sử trình duyệt → coi là dữ liệu chưa tin cậy, kiểm kiểu từng trường. */
function readState(state: unknown): Partial<Record<keyof AuthRedirectState, unknown>> {
  return typeof state === 'object' && state !== null ? state : {};
}

/** Trang quay lại sau đăng nhập; không hợp lệ / trỏ về chính màn auth → trang chủ. */
export function returnToFromState(state: unknown): string {
  const from = readState(state).from;
  if (typeof from !== 'string' || !isSafeInternalPath(from)) return '/';
  const pathname = new URL(from, 'http://minishop.invalid').pathname;
  return pathname === '/login' || pathname === '/register' ? '/' : from;
}

/** Email điền sẵn ở màn đăng nhập (nếu có). */
export function emailFromState(state: unknown): string {
  const email = readState(state).email;
  return typeof email === 'string' ? email : '';
}
