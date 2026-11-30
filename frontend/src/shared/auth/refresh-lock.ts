/** Tên khoá Web Locks dùng chung cho mọi tab cùng origin. */
export const REFRESH_LOCK_NAME = 'minishop-auth-refresh';

/**
 * Chạy `task` trong khoá độc quyền giữa các tab (Web Locks API).
 *
 * Refresh token xoay vòng có phát hiện dùng lại: hai tab gửi /auth/refresh cùng lúc với cùng cookie
 * sẽ bị server coi là reuse và thu hồi cả phiên. Khoá đảm bảo các tab refresh lần lượt — tab sau
 * gửi cookie MỚI mà tab trước vừa nhận. Trình duyệt không có Web Locks thì chạy thẳng (vẫn có
 * single-flight trong tab).
 */
export function withRefreshLock<T>(task: () => Promise<T>): Promise<T> {
  const locks = typeof navigator === 'undefined' ? undefined : navigator.locks;
  // `navigator.locks` có thể thiếu: trình duyệt cũ, ngữ cảnh không bảo mật (http ngoài localhost), jsdom.
  if (!locks) return task();
  return locks.request(REFRESH_LOCK_NAME, { mode: 'exclusive' }, task);
}
