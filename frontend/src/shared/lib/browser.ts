/**
 * Thao tác trình duyệt gom một chỗ để test thay được (jsdom không cài `location.reload`).
 * Dùng `browser.reload()` thay vì gọi thẳng `window.location.reload()`.
 */
export const browser = {
  reload(): void {
    window.location.reload();
  },
};
