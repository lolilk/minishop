import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { afterAll, afterEach, beforeAll, vi } from 'vitest';
import { useI18nStore } from '@/shared/i18n';
import { vi as viMessages } from '@/shared/i18n/messages/vi';
import { server } from '@/test/msw/server';
import { fakeSignalR } from '@/test/signalr';

// SignalR giả cho mọi test: app mở kết nối realtime khi khách đăng nhập (N8) — không được chạm mạng thật.
vi.mock('@microsoft/signalr', () => import('@/test/signalr'));

// findBy*/waitFor mặc định chờ 1 s: máy chậm (Windows + jsdom, chạy song song nhiều worker) có test cần
// 1–3 s để render xong → đỏ giả. Đây là giới hạn cho TỪNG lần chờ; testTimeout của Vitest (5 s) vẫn tính cho cả test.
configure({ asyncUtilTimeout: 5000 });

beforeAll(() => {
  // Request không có handler là lỗi: test phải khai báo rõ mạng mà nó dùng.
  server.listen({ onUnhandledFrame: 'error' });
});

afterEach(() => {
  cleanup();
  // N10: mọi test bắt đầu bằng tiếng Việt (mặc định) — test đổi sang English không làm lệch test sau.
  useI18nStore.setState({ locale: 'vi', messages: viMessages });
  document.documentElement.lang = 'vi';
  server.resetHandlers();
  fakeSignalR.reset();
});

afterAll(() => {
  server.close();
});
