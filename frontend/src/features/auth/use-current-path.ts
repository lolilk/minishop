import { useLocation } from 'react-router';

/** Đường dẫn hiện tại (pathname + search + hash) để quay lại sau khi đăng nhập. */
export function useCurrentPath(): string {
  const { pathname, search, hash } = useLocation();
  return `${pathname}${search}${hash}`;
}
