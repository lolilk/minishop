import { useRef } from 'react';

/**
 * Trả focus về nút đã mở dialog khi dialog đóng. Dialog/AlertDialog của Radix chỉ tự làm việc này khi mở
 * bằng `*Trigger`; ở đây dialog được mở có điều khiển (một dialog dùng chung cho mọi dòng của bảng) nên
 * Radix sẽ đưa focus về `<body>` — người dùng bàn phím bị "lạc". Gắn 2 handler vào `*Content`.
 */
export function useReturnFocus() {
  const opener = useRef<HTMLElement | null>(null);
  return {
    onOpenAutoFocus: () => {
      opener.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
    },
    onCloseAutoFocus: (event: Event) => {
      const target = opener.current;
      opener.current = null;
      if (target?.isConnected) {
        event.preventDefault();
        target.focus();
      }
    },
  };
}
